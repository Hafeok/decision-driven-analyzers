using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using DecisionDriven.Analyzers.Rules;
using DecisionDriven.Report.Metadata;

namespace DecisionDriven.Report.Acts;

/// <summary>
/// The methods of the assemblies read that look like acts, each with why.
/// </summary>
/// <remarks>
/// <para>
/// <c>Acts.ActsAreProposedFromWhatWasBuilt</c>. A method is proposed when both hold. It reaches a
/// write outside the process (<see cref="OutsideWrites"/>), through what it calls and through the
/// implementations of the contracts it calls. And it stands on a boundary: another assembly calls
/// it, it implements a contract, it is handed over as a delegate, or nothing that was read calls it
/// at all. A method inside the boundary is a step of whichever act called it.
/// </para>
/// <para>
/// Methods are followed by name, an overload set as one, the way the seam measures read them. A
/// lambda, an iterator and an async method are read as the method they were written in. A call
/// through a contract reaches every implementation that was read, so a caller of a contract is
/// proposed when any implementation writes; overrides of a base class are not followed.
/// </para>
/// </remarks>
internal static class ActProposal
{
    /// <summary>
    /// A proposed act: every overload's documentation id, why it is on a boundary, what it reaches,
    /// and how many contracts stand between it and the nearest write.
    /// </summary>
    /// <remarks>
    /// The count is what tells the method that hands a thing to a store from the one that calls a
    /// service that calls a service that logs to a file. Where every service is behind a contract,
    /// nearly everything reaches a write somewhere, and only the near ones are the method's own.
    /// </remarks>
    internal sealed record Proposed(string Assembly, IReadOnlyList<string> Ids, string Boundary, IReadOnlyList<string> Writes, int Contracts);

    /// <summary>What was read, for the summary line.</summary>
    /// <param name="Acts">The methods on a boundary that reach a write.</param>
    /// <param name="Candidates">How many methods could have been an act.</param>
    /// <param name="ReachAWrite">How many of them reach a write, on a boundary or not.</param>
    /// <param name="Distance">For every method that reaches a write, by documentation id, how many contracts away it is.</param>
    /// <param name="Reaching">Every method and contract member that reaches a write, as these readers key them.</param>
    /// <param name="Kinds">What each of them reaches: the kinds of write outside the process.</param>
    internal sealed record Reading(
        IReadOnlyList<Proposed> Acts,
        int Candidates,
        int ReachAWrite,
        IReadOnlyDictionary<string, int> Distance,
        IReadOnlySet<Key> Reaching,
        IReadOnlyDictionary<Key, SortedSet<string>> Kinds);

    /// <summary>A method as these readers follow it: its written type and its name, overloads together.</summary>
    internal readonly record struct Key(Members.TypeKey Type, string Name);

    private sealed class Candidate
    {
        internal List<string> Ids { get; } = new List<string>();

        internal bool Public { get; set; }
    }

    internal static Reading Compute(IReadOnlyList<LoadedAssembly> assemblies, Facts.Declarations? declarations = null)
    {
        Facts.Declarations declared = declarations ?? Facts.Declarations.None;
        HashSet<Key> defined = new HashSet<Key>();
        Dictionary<Key, Candidate> candidates = new Dictionary<Key, Candidate>();
        Dictionary<Key, List<Key>> implementations = new Dictionary<Key, List<Key>>();
        HashSet<Key> implementing = new HashSet<Key>();
        HashSet<Members.TypeKey> written = new HashSet<Members.TypeKey>();

        foreach (LoadedAssembly assembly in assemblies)
        {
            MetadataReader reader = assembly.Reader;

            foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
            {
                if (Types.IsWritten(reader, handle))
                {
                    written.Add(new Members.TypeKey(assembly.Name, TypeNames.Of(reader, handle)));
                }
            }
        }

        foreach (LoadedAssembly assembly in assemblies)
        {
            MetadataReader reader = assembly.Reader;

            foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
            {
                TypeDefinition type = reader.GetTypeDefinition(handle);
                Members.TypeKey typeKey = new Members.TypeKey(assembly.Name, TypeNames.Of(reader, handle));
                bool topLevel = type.GetDeclaringType().IsNil && Types.IsWritten(reader, handle) && !Types.IsInterface(type);

                // The contracts this type implements, among those read.
                List<Members.TypeKey> contracts = new List<Members.TypeKey>();
                foreach (InterfaceImplementationHandle implemented in type.GetInterfaceImplementations())
                {
                    if (Members.OwnerOf(assembly, reader.GetInterfaceImplementation(implemented).Interface) is { } contract
                        && written.Contains(contract))
                    {
                        contracts.Add(contract);
                    }
                }

                foreach (MethodDefinitionHandle methodHandle in type.GetMethods())
                {
                    MethodDefinition method = reader.GetMethodDefinition(methodHandle);
                    string name = reader.GetString(method.Name);
                    Key key = new Key(typeKey, name);
                    defined.Add(key);

                    // An explicit implementation is named Namespace.IContract.Member.
                    string member = name.Substring(name.LastIndexOf('.') + 1);
                    foreach (Members.TypeKey contract in contracts)
                    {
                        Key contractMember = new Key(contract, member);
                        if (!implementations.TryGetValue(contractMember, out List<Key>? list))
                        {
                            implementations[contractMember] = list = new List<Key>();
                        }

                        list.Add(key);
                    }

                    if (!topLevel || !IsOrdinary(method, name) || assembly.Body(method) is null || Sources.IsGenerated(assembly, methodHandle))
                    {
                        continue;
                    }

                    if (!candidates.TryGetValue(key, out Candidate? candidate))
                    {
                        candidates[key] = candidate = new Candidate();
                    }

                    candidate.Ids.Add(DocumentationIds.Method(reader, methodHandle));
                    candidate.Public |= (method.Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public;
                }
            }
        }

        // An implementation counts only where the contract really has the member.
        foreach (KeyValuePair<Key, List<Key>> pair in implementations)
        {
            if (defined.Contains(pair.Key))
            {
                implementing.UnionWith(pair.Value);
            }
        }

        Dictionary<Key, HashSet<Key>> callers = new Dictionary<Key, HashSet<Key>>();
        Dictionary<Key, SortedSet<string>> reach = new Dictionary<Key, SortedSet<string>>();
        HashSet<Key> handedOver = new HashSet<Key>();
        HashSet<(Key Contract, Key Implementation)> crossings = new HashSet<(Key, Key)>();
        Dictionary<Key, int> distance = new Dictionary<Key, int>();

        void Edge(Key from, Key to)
        {
            if (from.Equals(to))
            {
                return;
            }

            if (!callers.TryGetValue(to, out HashSet<Key>? set))
            {
                callers[to] = set = new HashSet<Key>();
            }

            set.Add(from);
        }

        foreach (KeyValuePair<Key, List<Key>> pair in implementations)
        {
            if (defined.Contains(pair.Key))
            {
                foreach (Key implementation in pair.Value)
                {
                    Edge(pair.Key, implementation);
                    crossings.Add((pair.Key, implementation));
                }
            }
        }

        foreach (LoadedAssembly assembly in assemblies)
        {
            MetadataReader reader = assembly.Reader;

            foreach (MethodDefinitionHandle handle in reader.MethodDefinitions)
            {
                MethodDefinition method = reader.GetMethodDefinition(handle);

                if (assembly.Body(method) is not { } body)
                {
                    continue;
                }

                Key owner = Owner(assembly, method);

                foreach ((int code, EntityHandle token) in Il.Instructions(body))
                {
                    if (token.IsNil || Members.Called(assembly, token) is not ({ } type, { } name))
                    {
                        continue;
                    }

                    Key target = new Key(type, name);

                    if (!defined.Contains(target))
                    {
                        if (DeclaredWrites.Kind(type.FullName, name, declared) is { } kind)
                        {
                            if (!reach.TryGetValue(owner, out SortedSet<string>? kinds))
                            {
                                reach[owner] = kinds = new SortedSet<string>(StringComparer.Ordinal);
                            }

                            kinds.Add(kind);
                            distance[owner] = 0;
                        }

                        continue;
                    }

                    target = OwnerOfGenerated(target);

                    // ldftn, ldvirtftn: the method is handed to someone to call later. Whoever hands
                    // it over does not do what it does.
                    if (code is 0xFE06 or 0xFE07)
                    {
                        if (!target.Equals(owner))
                        {
                            handedOver.Add(target);
                        }

                        continue;
                    }

                    Edge(owner, target);
                }
            }
        }

        // What each method reaches, carried up to everything that calls it.
        Queue<Key> work = new Queue<Key>(reach.Keys);
        while (work.Count > 0)
        {
            Key current = work.Dequeue();

            if (!callers.TryGetValue(current, out HashSet<Key>? above))
            {
                continue;
            }

            foreach (Key caller in above)
            {
                if (!reach.TryGetValue(caller, out SortedSet<string>? kinds))
                {
                    reach[caller] = kinds = new SortedSet<string>(StringComparer.Ordinal);
                }

                int before = kinds.Count;
                kinds.UnionWith(reach[current]);

                // A step from a contract's member to an implementation of it crosses one contract.
                int through = distance[current] + (crossings.Contains((caller, current)) ? 1 : 0);
                bool nearer = !distance.TryGetValue(caller, out int known) || through < known;

                if (nearer)
                {
                    distance[caller] = through;
                }

                if (kinds.Count > before || nearer)
                {
                    work.Enqueue(caller);
                }
            }
        }

        List<Proposed> proposed = new List<Proposed>();
        Dictionary<string, int> distances = new Dictionary<string, int>(StringComparer.Ordinal);
        int reaching = 0;

        foreach (KeyValuePair<Key, Candidate> pair in candidates)
        {
            Key key = pair.Key;

            if (!reach.TryGetValue(key, out SortedSet<string>? writes))
            {
                continue;
            }

            reaching++;

            foreach (string id in pair.Value.Ids)
            {
                distances[id] = distance[key];
            }

            if (Boundary(key, pair.Value, callers, handedOver, implementing) is { } boundary)
            {
                proposed.Add(new Proposed(
                    key.Type.Assembly,
                    pair.Value.Ids.OrderBy(id => id, StringComparer.Ordinal).ToList(),
                    boundary,
                    writes.ToList(),
                    distance[key]));
            }
        }

        proposed.Sort((a, b) =>
        {
            int byAssembly = string.CompareOrdinal(a.Assembly, b.Assembly);
            return byAssembly != 0 ? byAssembly : string.CompareOrdinal(a.Ids[0], b.Ids[0]);
        });

        return new Reading(proposed, candidates.Count, reaching, distances, new HashSet<Key>(reach.Keys), reach);
    }

    private static string? Boundary(
        Key key,
        Candidate candidate,
        Dictionary<Key, HashSet<Key>> callers,
        HashSet<Key> handedOver,
        HashSet<Key> implementing)
    {
        if (handedOver.Contains(key))
        {
            return "handed over as a delegate";
        }

        if (candidate.Public && implementing.Contains(key))
        {
            return "implements a contract";
        }

        if (!callers.TryGetValue(key, out HashSet<Key>? above) || above.Count == 0)
        {
            return key.Name is "Main" or "<Main>$" ? "the program's entry" : "nothing that was read calls it";
        }

        return above.Any(caller => caller.Type.Assembly != key.Type.Assembly) ? "called from another assembly" : null;
    }

    /// <summary>
    /// An ordinary method that is not private: not a constructor, an accessor or an operator, and
    /// not something the compiler wrote.
    /// </summary>
    private static bool IsOrdinary(MethodDefinition method, string name) =>
        (method.Attributes & (MethodAttributes.SpecialName | MethodAttributes.RTSpecialName)) == 0
        && (method.Attributes & MethodAttributes.MemberAccessMask) != MethodAttributes.Private
        && name.IndexOf('<') < 0;

    /// <summary>The method a body was written in.</summary>
    internal static Key Owner(LoadedAssembly assembly, MethodDefinition method)
    {
        MetadataReader reader = assembly.Reader;
        TypeDefinitionHandle declaring = method.GetDeclaringType();
        string name = reader.GetString(method.Name);
        string? outer = Between(name);

        // A state machine's MoveNext: the method is named by the type the compiler made for it.
        if (outer is null)
        {
            TypeDefinitionHandle current = declaring;

            while (!current.IsNil)
            {
                TypeDefinition type = reader.GetTypeDefinition(current);

                if (Between(reader.GetString(type.Name)) is { } named)
                {
                    outer = named;
                    break;
                }

                current = type.GetDeclaringType();
            }
        }

        TypeDefinitionHandle author = Types.Author(reader, declaring);
        return new Key(new Members.TypeKey(assembly.Name, TypeNames.Of(reader, author)), outer ?? name);
    }

    /// <summary>The same, for a call that names a compiler-made method: a local function or a lambda.</summary>
    private static Key OwnerOfGenerated(Key target)
    {
        if (Between(target.Name) is not { } outer)
        {
            return target;
        }

        // Compiler-made types are nested in the type that wrote them: cut the name back to it.
        string type = target.Type.FullName;
        int generated = type.IndexOf("+<", StringComparison.Ordinal);

        return new Key(new Members.TypeKey(target.Type.Assembly, generated < 0 ? type : type.Substring(0, generated)), outer);
    }

    /// <summary>The written method's name in a compiler-made one: <c>&lt;Name&gt;b__0</c>, <c>&lt;Name&gt;d__3</c>.</summary>
    private static string? Between(string name)
    {
        if (name.Length < 3 || name[0] != '<' || name[1] == '>')
        {
            return null;
        }

        int close = name.IndexOf('>');
        return close > 1 ? name.Substring(1, close - 1) : null;
    }
}
