using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Metadata;
using DecisionDriven.Analyzers.Facts;
using DecisionDriven.Report.Metadata;

namespace DecisionDriven.Report.Facts;

/// <summary>
/// <c>seam.unused-members</c>: the share of interface members that nothing calls.
/// </summary>
/// <remarks>
/// <para>
/// <c>MeasuredRules.UnusedInterfaceMembersAreMeasured</c>. An interface is a seam, and every member
/// of it is paid for by each implementer whether or not anybody calls it. A member with no caller
/// is cost with nothing bought. One compilation cannot know this, because the callers of an
/// interface are mostly in other assemblies; the whole set of built assemblies can.
/// </para>
/// <para>
/// A member is a property, an event or a method name: an overload set is one member, used when any
/// overload is called. An implementation is not a call. An interface with no caller at all among
/// the assemblies read is unknown, not unused: its callers are somewhere that was not read, which
/// is the ordinary state of a library's public surface.
/// </para>
/// </remarks>
internal static class UnusedMembers
{
    internal const string Measure = "seam.unused-members";

    internal const string Decide = "remove the member from the interface, or call it";

    /// <summary>One measure record for every assembly read, and a site for each unused member.</summary>
    internal static void Compute(IReadOnlyList<LoadedAssembly> assemblies, FactsFile facts, ISet<string> baseline)
    {
        // Every written interface: its members by name, each with the documentation id of its declaration.
        Dictionary<Members.TypeKey, SortedDictionary<string, string>> interfaces =
            new Dictionary<Members.TypeKey, SortedDictionary<string, string>>();

        foreach (LoadedAssembly assembly in assemblies)
        {
            MetadataReader reader = assembly.Reader;

            foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
            {
                TypeDefinition type = reader.GetTypeDefinition(handle);

                if (Types.IsInterface(type) && Types.IsWritten(reader, handle))
                {
                    interfaces[new Members.TypeKey(assembly.Name, TypeNames.Of(reader, handle))] = Declared(reader, handle, type);
                }
            }
        }

        Dictionary<Members.TypeKey, HashSet<string>> used =
            interfaces.Keys.ToDictionary(key => key, _ => new HashSet<string>(StringComparer.Ordinal));

        foreach (LoadedAssembly assembly in assemblies)
        {
            MetadataReader reader = assembly.Reader;

            foreach (MethodDefinitionHandle handle in reader.MethodDefinitions)
            {
                if (assembly.Body(reader.GetMethodDefinition(handle)) is not { } body)
                {
                    continue;
                }

                foreach ((Il.Use use, EntityHandle operand) in Il.Members(body))
                {
                    if (use == Il.Use.Call
                        && Members.Called(assembly, operand) is ({ } owner, { } name)
                        && used.TryGetValue(owner, out HashSet<string>? members))
                    {
                        members.Add(Members.MemberOf(name));
                    }
                }
            }
        }

        facts.Decide[Measure] = Decide;

        foreach (LoadedAssembly assembly in assemblies.OrderBy(a => a.Name, StringComparer.Ordinal))
        {
            int sites = 0;
            int opportunities = 0;
            int unknown = 0;

            foreach (KeyValuePair<Members.TypeKey, SortedDictionary<string, string>> declared in interfaces
                .Where(pair => pair.Key.Assembly == assembly.Name)
                .OrderBy(pair => pair.Key.FullName, StringComparer.Ordinal))
            {
                HashSet<string> calls = used[declared.Key];

                if (calls.Count == 0)
                {
                    unknown += declared.Value.Count;
                    continue;
                }

                opportunities += declared.Value.Count;
                string name = declared.Key.FullName.Replace('+', '.');

                foreach (KeyValuePair<string, string> member in declared.Value)
                {
                    if (calls.Contains(member.Key))
                    {
                        continue;
                    }

                    sites++;
                    facts.Sites.Add(new SiteFact(
                        Measure,
                        assembly.Name,
                        isNew: !baseline.Contains(Key(Measure, assembly.Name, member.Value)),
                        member.Value,
                        "Nothing that was read calls '" + name + "." + member.Key + "', and every implementer of the interface carries it"));
                }
            }

            facts.Measures.Add(new MeasureFact(Measure, assembly.Name, sites, opportunities, unknown));
        }
    }

    /// <summary>How a site is told apart from another when comparing with a baseline.</summary>
    internal static string Key(string measure, string assembly, string symbol) => measure + "\t" + assembly + "\t" + symbol;

    private static SortedDictionary<string, string> Declared(MetadataReader reader, TypeDefinitionHandle handle, TypeDefinition type)
    {
        SortedDictionary<string, string> members = new SortedDictionary<string, string>(StringComparer.Ordinal);

        foreach (PropertyDefinitionHandle property in type.GetProperties())
        {
            members[reader.GetString(reader.GetPropertyDefinition(property).Name)] = DocumentationIds.Property(reader, handle, property);
        }

        foreach (EventDefinitionHandle @event in type.GetEvents())
        {
            members[reader.GetString(reader.GetEventDefinition(@event).Name)] = DocumentationIds.Event(reader, handle, @event);
        }

        foreach (MethodDefinitionHandle method in type.GetMethods())
        {
            string name = Members.MemberOf(reader.GetString(reader.GetMethodDefinition(method).Name));

            // An accessor is its property or event, which is already there; of an overload set the
            // first declaration is where the member is shown.
            if (!members.ContainsKey(name))
            {
                members[name] = DocumentationIds.Method(reader, method);
            }
        }

        return members;
    }
}
