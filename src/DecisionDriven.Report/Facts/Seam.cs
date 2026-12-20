using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Reflection.Metadata;
using DecisionDriven.Analyzers.Facts;
using DecisionDriven.Report.Metadata;

namespace DecisionDriven.Report.Facts;

/// <summary>
/// The seam measure for interfaces: what an interface costs as it stands, against the best nearby
/// structure found.
/// </summary>
/// <remarks>
/// <para>
/// <c>MeasuredRules.SeamExcessIsMeasured</c>. An interface settles something once, its seam, and
/// leaves the rest to every caller, the residual. The total is the seam plus the residual at each
/// caller. Both are counted in the same units: one for the declaration, one for each
/// implementation that takes it on, one for each property and event, and one for each method plus
/// one for each of its parameters.
/// </para>
/// <para>
/// A caller is a type that calls the interface. What is left to it is every unit of the interface
/// it does not use, which it must still read past; every cast from the interface down to a type
/// that implements it; and every call that passes a literal <c>true</c> or <c>false</c> as a flag.
/// </para>
/// <para>
/// The best found is a bounded search, not an optimum: drop the members nobody calls, then group
/// the callers by the members they use and merge groups while the total falls. Excess is
/// (total - best) / total.
/// </para>
/// <para>
/// <c>MeasuredRules.UncutInterfacesAreMeasured</c> is the other side: an interface with one
/// implementation or one caller cuts no edge, and is a seam bought below the volume that pays for it.
/// </para>
/// </remarks>
internal static class Seam
{
    internal const string Excess = "seam.excess";

    internal const string Uncut = "seam.uncut-interfaces";

    internal const string ExcessDecide = "restructure the interface as the best found says";

    internal const string UncutDecide = "use the implementation directly until a second implementation or caller exists";

    /// <summary>More distinct caller groups than this and only the unused members are dropped.</summary>
    private const int SearchLimit = 48;

    internal static void Compute(IReadOnlyList<LoadedAssembly> assemblies, FactsFile facts, ISet<string> baseline)
    {
        Dictionary<Members.TypeKey, Contract> contracts = Contracts(assemblies);
        Read(assemblies, contracts);

        facts.Decide[Excess] = ExcessDecide;
        facts.Decide[Uncut] = UncutDecide;

        foreach (LoadedAssembly assembly in assemblies.OrderBy(a => a.Name, StringComparer.Ordinal))
        {
            int over = 0;
            int total = 0;
            int unknownUnits = 0;
            int uncut = 0;
            int cut = 0;
            int unknownInterfaces = 0;

            foreach (Contract contract in contracts.Values
                .Where(c => c.Key.Assembly == assembly.Name)
                .OrderBy(c => c.Key.FullName, StringComparer.Ordinal))
            {
                string name = contract.Key.FullName.Replace('+', '.');

                // Nobody that was read calls it: its callers are somewhere else, and so is its cost.
                if (contract.Callers.Count == 0)
                {
                    unknownUnits += contract.Seam;
                    unknownInterfaces++;
                    continue;
                }

                cut++;
                if (contract.Implementers <= 1 || contract.Callers.Count <= 1)
                {
                    uncut++;
                    facts.Sites.Add(new SiteFact(
                        Uncut,
                        assembly.Name,
                        isNew: !baseline.Contains(UnusedMembers.Key(Uncut, assembly.Name, contract.Id)),
                        contract.Id,
                        $"'{name}' has {Count(contract.Implementers, "implementation")} and {Count(contract.Callers.Count, "caller")} among what was read, so it cuts no edge between them"));
                }

                int actual = contract.Total();
                (int best, string how) = Best(contract);

                total += actual;
                over += actual - best;

                if (best < actual)
                {
                    int residual = actual - contract.Seam;
                    facts.Sites.Add(new SiteFact(
                        Excess,
                        assembly.Name,
                        isNew: !baseline.Contains(UnusedMembers.Key(Excess, assembly.Name, contract.Id)),
                        contract.Id,
                        $"'{name}' costs {Number(actual)}: a seam of {Number(contract.Seam)} and {Number(residual)} left to its {Count(contract.Callers.Count, "caller")}. Best found is {Number(best)}: {how}"));
                }
            }

            facts.Measures.Add(new MeasureFact(Excess, assembly.Name, over, total, unknownUnits));
            facts.Measures.Add(new MeasureFact(Uncut, assembly.Name, uncut, cut, unknownInterfaces));
        }
    }

    /// <summary>The cheapest nearby structure found, and what it is.</summary>
    internal static (int Total, string How) Best(Contract contract)
    {
        int best = contract.Total();
        string how = "as it is";

        // Drop what nobody calls.
        HashSet<string> called = new HashSet<string>(contract.Callers.Values.SelectMany(c => c.Used), StringComparer.Ordinal);
        List<string> unused = contract.Units.Keys.Where(member => !called.Contains(member)).ToList();

        if (unused.Count > 0)
        {
            int dropped = Cost(contract, new[] { called });
            if (dropped < best)
            {
                best = dropped;
                how = "drop " + Names(unused);
            }
        }

        // Group the callers by what they use, and merge groups while the total falls.
        List<HashSet<string>> roles = contract.Callers.Values
            .Select(c => string.Join("\n", c.Used.OrderBy(m => m, StringComparer.Ordinal)))
            .Distinct(StringComparer.Ordinal)
            .Select(joined => new HashSet<string>(joined.Split('\n'), StringComparer.Ordinal))
            .ToList();

        if (roles.Count < 2 || roles.Count > SearchLimit)
        {
            return (best, how);
        }

        while (true)
        {
            int current = Cost(contract, roles);
            if (current < best)
            {
                best = current;
                how = roles.Count == 1
                    ? "drop " + Names(unused)
                    : "split it into " + Number(roles.Count) + " roles, " + Roles(roles);
            }

            if (roles.Count == 1)
            {
                break;
            }

            // The merge that leaves the lowest total, whether or not it is lower than now: a
            // better structure can lie beyond a worse one.
            int lowest = int.MaxValue;
            (int A, int B) pair = (0, 1);

            for (int a = 0; a < roles.Count; a++)
            {
                for (int b = a + 1; b < roles.Count; b++)
                {
                    List<HashSet<string>> merged = Merge(roles, a, b);
                    int cost = Cost(contract, merged);
                    if (cost < lowest)
                    {
                        lowest = cost;
                        pair = (a, b);
                    }
                }
            }

            roles = Merge(roles, pair.A, pair.B);
        }

        return (best, how);
    }

    /// <summary>
    /// The total when the interface is these role interfaces instead: each role's seam once, and
    /// each caller left with the cheapest set of roles that covers what it uses.
    /// </summary>
    private static int Cost(Contract contract, IReadOnlyList<HashSet<string>> roles)
    {
        int total = 0;

        // Each role is declared once, and every implementation takes on one more interface.
        foreach (HashSet<string> role in roles)
        {
            total += 1 + contract.Implementers + role.Sum(member => contract.Units[member]);
        }

        foreach (Caller caller in contract.Callers.Values)
        {
            // A caller takes the smallest single role that holds everything it uses. The search
            // only ever merges the groups the callers started in, so one always does.
            int skipped = int.MaxValue;

            foreach (HashSet<string> role in roles)
            {
                if (caller.Used.IsSubsetOf(role))
                {
                    skipped = Math.Min(skipped, role.Where(member => !caller.Used.Contains(member)).Sum(member => contract.Units[member]));
                }
            }

            total += (skipped == int.MaxValue ? 0 : skipped) + caller.Casts + caller.Flags;
        }

        return total;
    }

    private static List<HashSet<string>> Merge(List<HashSet<string>> roles, int a, int b)
    {
        List<HashSet<string>> merged = new List<HashSet<string>>();

        for (int i = 0; i < roles.Count; i++)
        {
            if (i != a && i != b)
            {
                merged.Add(roles[i]);
            }
        }

        HashSet<string> union = new HashSet<string>(roles[a], StringComparer.Ordinal);
        union.UnionWith(roles[b]);
        merged.Add(union);

        return merged;
    }

    private static Dictionary<Members.TypeKey, Contract> Contracts(IReadOnlyList<LoadedAssembly> assemblies)
    {
        Dictionary<Members.TypeKey, Contract> contracts = new Dictionary<Members.TypeKey, Contract>();

        foreach (LoadedAssembly assembly in assemblies)
        {
            MetadataReader reader = assembly.Reader;

            foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
            {
                TypeDefinition type = reader.GetTypeDefinition(handle);

                if (!Types.IsInterface(type) || !Types.IsWritten(reader, handle))
                {
                    continue;
                }

                Contract contract = new Contract(
                    new Members.TypeKey(assembly.Name, TypeNames.Of(reader, handle)),
                    DocumentationIds.Type(reader, handle));

                foreach (PropertyDefinitionHandle property in type.GetProperties())
                {
                    contract.Units[reader.GetString(reader.GetPropertyDefinition(property).Name)] = 1;
                }

                foreach (EventDefinitionHandle @event in type.GetEvents())
                {
                    contract.Units[reader.GetString(reader.GetEventDefinition(@event).Name)] = 1;
                }

                foreach (MethodDefinitionHandle method in type.GetMethods())
                {
                    string raw = reader.GetString(reader.GetMethodDefinition(method).Name);
                    string member = Members.MemberOf(raw);

                    // An accessor is its property or event, which is one unit already.
                    if (member != raw)
                    {
                        continue;
                    }

                    ImmutableArray<string> parameters = DocumentationIds.ParameterTypes(reader, method);
                    contract.Units[member] = (contract.Units.TryGetValue(member, out int sofar) ? sofar : 0) + 1 + parameters.Length;

                    if (parameters.Length > 0 && parameters[parameters.Length - 1] == "System.Boolean")
                    {
                        contract.Flagged.Add(member);
                    }
                }

                if (contract.Units.Count > 0)
                {
                    contracts[contract.Key] = contract;
                }
            }
        }

        return contracts;
    }

    private static void Read(IReadOnlyList<LoadedAssembly> assemblies, Dictionary<Members.TypeKey, Contract> contracts)
    {
        // Which contracts each implementing type implements, for telling a cast down from one.
        Dictionary<Members.TypeKey, List<Contract>> implemented = new Dictionary<Members.TypeKey, List<Contract>>();

        foreach (LoadedAssembly assembly in assemblies)
        {
            MetadataReader reader = assembly.Reader;
            bool tests = assembly.Name.EndsWith(".Tests", StringComparison.Ordinal) || assembly.Name.EndsWith(".Test", StringComparison.Ordinal);

            foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
            {
                TypeDefinition type = reader.GetTypeDefinition(handle);
                if (Types.IsInterface(type))
                {
                    continue;
                }

                foreach (InterfaceImplementationHandle implementation in type.GetInterfaceImplementations())
                {
                    if (Members.OwnerOf(assembly, reader.GetInterfaceImplementation(implementation).Interface) is not { } key
                        || !contracts.TryGetValue(key, out Contract? contract))
                    {
                        continue;
                    }

                    // A test double is not a second implementation.
                    if (!tests)
                    {
                        contract.Implementers++;
                    }

                    Members.TypeKey self = new Members.TypeKey(assembly.Name, TypeNames.Of(reader, handle));
                    if (!implemented.TryGetValue(self, out List<Contract>? list))
                    {
                        list = new List<Contract>();
                        implemented.Add(self, list);
                    }

                    list.Add(contract);
                }
            }
        }

        foreach (LoadedAssembly assembly in assemblies)
        {
            MetadataReader reader = assembly.Reader;

            foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
            {
                TypeDefinition type = reader.GetTypeDefinition(handle);
                string author = assembly.Name + "/" + TypeNames.Of(reader, Types.Author(reader, handle), '.');

                foreach (MethodDefinitionHandle methodHandle in type.GetMethods())
                {
                    if (assembly.Body(reader.GetMethodDefinition(methodHandle)) is not { } body)
                    {
                        continue;
                    }

                    List<Contract> castTo = new List<Contract>();
                    HashSet<Contract> usedHere = new HashSet<Contract>();
                    int previous = 0;

                    foreach ((int code, EntityHandle token) in Il.Instructions(body))
                    {
                        switch (code)
                        {
                            // castclass, isinst
                            case 0x74:
                            case 0x75:
                                if (Members.OwnerOf(assembly, token) is { } target
                                    && implemented.TryGetValue(target, out List<Contract>? down))
                                {
                                    castTo.AddRange(down);
                                }

                                break;

                            // call, callvirt, ldftn, ldvirtftn
                            case 0x28:
                            case 0x6F:
                            case 0xFE06:
                            case 0xFE07:
                                if (Members.Called(assembly, token) is ({ } owner, { } name)
                                    && contracts.TryGetValue(owner, out Contract? contract))
                                {
                                    string member = Members.MemberOf(name);
                                    Caller caller = contract.CallerFor(author);
                                    caller.Used.Add(member);
                                    usedHere.Add(contract);

                                    // ldc.i4.0 or ldc.i4.1 as the last thing loaded before the call.
                                    if (previous is 0x16 or 0x17 && contract.Flagged.Contains(member))
                                    {
                                        caller.Flags++;
                                    }
                                }

                                break;
                        }

                        previous = code;
                    }

                    // A cast counts against a contract only in a method that also uses that contract.
                    foreach (Contract down in castTo)
                    {
                        if (usedHere.Contains(down))
                        {
                            down.CallerFor(author).Casts++;
                        }
                    }
                }
            }
        }
    }

    private static string Count(int number, string noun) =>
        number.ToString(CultureInfo.InvariantCulture) + " " + noun + (number == 1 ? string.Empty : "s");

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    /// <summary>The roles, smallest first; past three, how many more.</summary>
    private static string Roles(IReadOnlyList<HashSet<string>> roles)
    {
        List<string> written = roles
            .Select(role => "{" + string.Join(", ", role.OrderBy(m => m, StringComparer.Ordinal)) + "}")
            .OrderBy(role => role.Length)
            .ThenBy(role => role, StringComparer.Ordinal)
            .ToList();

        return written.Count <= 3
            ? string.Join(" and ", written)
            : string.Join(", ", written.Take(3)) + " and " + Number(written.Count - 3) + " more";
    }

    private static string Names(IReadOnlyList<string> members) =>
        members.Count <= 4
            ? string.Join(", ", members.OrderBy(m => m, StringComparer.Ordinal))
            : string.Join(", ", members.OrderBy(m => m, StringComparer.Ordinal).Take(4)) + " and " + Number(members.Count - 4) + " more";

    /// <summary>One interface: its members in units, and who calls it.</summary>
    internal sealed class Contract
    {
        internal Contract(Members.TypeKey key, string id)
        {
            Key = key;
            Id = id;
        }

        internal Members.TypeKey Key { get; }

        /// <summary>The documentation id of the interface, where its sites are reported.</summary>
        internal string Id { get; }

        /// <summary>By member name: one, plus one per parameter of each overload.</summary>
        internal SortedDictionary<string, int> Units { get; } = new SortedDictionary<string, int>(StringComparer.Ordinal);

        /// <summary>The members whose last parameter is a bool.</summary>
        internal HashSet<string> Flagged { get; } = new HashSet<string>(StringComparer.Ordinal);

        internal int Implementers { get; set; }

        internal SortedDictionary<string, Caller> Callers { get; } = new SortedDictionary<string, Caller>(StringComparer.Ordinal);

        /// <summary>
        /// What the interface settles once: its declaration, its members, and one for each
        /// implementation that takes it on.
        /// </summary>
        internal int Seam => 1 + Implementers + Units.Values.Sum();

        internal Caller CallerFor(string author)
        {
            if (!Callers.TryGetValue(author, out Caller? caller))
            {
                caller = new Caller();
                Callers.Add(author, caller);
            }

            return caller;
        }

        /// <summary>The seam, and at every caller what it does not use, its casts and its flags.</summary>
        internal int Total() =>
            Seam + Callers.Values.Sum(caller =>
                Units.Where(unit => !caller.Used.Contains(unit.Key)).Sum(unit => unit.Value) + caller.Casts + caller.Flags);
    }

    /// <summary>One calling type.</summary>
    internal sealed class Caller
    {
        internal HashSet<string> Used { get; } = new HashSet<string>(StringComparer.Ordinal);

        internal int Casts { get; set; }

        internal int Flags { get; set; }
    }
}
