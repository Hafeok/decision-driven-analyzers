using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Metadata;
using DecisionDriven.Report.Metadata;

namespace DecisionDriven.Report.Facts;

/// <summary>
/// What a host wires around every act at startup: a retry on a kind of write, or a record of it.
/// </summary>
/// <remarks>
/// <para>
/// <c>MeasuredRules.WiringIsRead</c>. A resilience handler added to every HTTP client, a database
/// provider told to retry and instrumentation added to the host are tolerance and observability
/// that no act carries and no decorator of its contract does. They are calls to a closed list of
/// registration methods, each covering one kind of write outside the process, and they are read
/// wherever they are among the assemblies read.
/// </para>
/// <para>
/// Wiring found in one assembly covers the assemblies that reference it, which are the hosts that
/// use it, and everything those reference. That is generous where two hosts share a library and
/// only one wires a thing: the library's acts read as covered. What a registration was configured
/// to do is not read, so a handler with its retry turned off still counts.
/// </para>
/// </remarks>
internal sealed class Wiring
{
    internal const string Network = "the network";

    internal const string Database = "a database";

    internal const string Response = "the response";

    internal const string Cloud = "a cloud service";

    /// <summary>The registration methods that retry, by name, and the kind of write each covers.</summary>
    private static readonly Dictionary<string, string[]> Retrying = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["AddStandardResilienceHandler"] = new[] { Network },
        ["AddResilienceHandler"] = new[] { Network },
        ["AddStandardHedgingHandler"] = new[] { Network },
        ["AddPolicyHandler"] = new[] { Network },
        ["AddTransientHttpErrorPolicy"] = new[] { Network },
        ["EnableRetryOnFailure"] = new[] { Database },
        ["CreateExecutionStrategy"] = new[] { Database },
    };

    /// <summary>The registration methods that record, by name, and the kinds of write each covers.</summary>
    private static readonly Dictionary<string, string[]> Observing = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["AddAspNetCoreInstrumentation"] = new[] { Response },
        ["UseSerilogRequestLogging"] = new[] { Response },
        ["UseHttpLogging"] = new[] { Response },
        ["UseW3CLogging"] = new[] { Response },
        ["AddHttpClientInstrumentation"] = new[] { Network },
        ["AddGrpcClientInstrumentation"] = new[] { Network },
        ["AddEntityFrameworkCoreInstrumentation"] = new[] { Database },
        ["AddSqlClientInstrumentation"] = new[] { Database },
        ["AddRedisInstrumentation"] = new[] { Database },
        ["AddApplicationInsightsTelemetry"] = new[] { Response, Network, Database, Cloud },
        ["UseAzureMonitor"] = new[] { Response, Network, Database, Cloud },
    };

    private readonly Dictionary<string, SortedSet<string>> retried = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);

    private readonly Dictionary<string, SortedSet<string>> observed = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);

    private Wiring()
    {
    }

    /// <summary>How many registrations were found, for the summary line.</summary>
    internal int Found { get; private set; }

    /// <summary>The kinds of write that something wired retries, for an act in this assembly.</summary>
    internal ISet<string> Retried(string assembly) =>
        retried.TryGetValue(assembly, out SortedSet<string>? kinds) ? kinds : new SortedSet<string>();

    /// <summary>The kinds of write that something wired records, for an act in this assembly.</summary>
    internal ISet<string> Observed(string assembly) =>
        observed.TryGetValue(assembly, out SortedSet<string>? kinds) ? kinds : new SortedSet<string>();

    /// <summary>
    /// True when a client retries without being told to: the cloud vendors' own clients do.
    /// </summary>
    internal static bool RetriesByDefault(string kind) => kind == Cloud;

    internal static Wiring Read(IReadOnlyList<LoadedAssembly> assemblies)
    {
        Wiring wiring = new Wiring();
        HashSet<string> read = new HashSet<string>(assemblies.Select(a => a.Name), StringComparer.Ordinal);
        Dictionary<string, List<string>> references = assemblies.ToDictionary(
            a => a.Name,
            a => a.References().Where(read.Contains).ToList(),
            StringComparer.Ordinal);

        foreach (LoadedAssembly assembly in assemblies)
        {
            SortedSet<string> retries = new SortedSet<string>(StringComparer.Ordinal);
            SortedSet<string> records = new SortedSet<string>(StringComparer.Ordinal);
            MetadataReader reader = assembly.Reader;

            foreach (MethodDefinitionHandle handle in reader.MethodDefinitions)
            {
                if (assembly.Body(reader.GetMethodDefinition(handle)) is not { } body)
                {
                    continue;
                }

                foreach ((int code, EntityHandle token) in Il.Instructions(body))
                {
                    // A registration is somebody else's method: one this solution wrote under the
                    // same name is its own business.
                    if (code is not (0x28 or 0x6F) || token.IsNil
                        || Members.Called(assembly, token) is not ({ } type, { } name) || read.Contains(type.Assembly))
                    {
                        continue;
                    }

                    string simple = type.FullName.Substring(type.FullName.LastIndexOf('.') + 1);
                    string[]? retry = Retrying.TryGetValue(name, out string[]? kinds) ? kinds : null;
                    string[]? record = Observing.TryGetValue(name, out kinds) ? kinds : null;

                    // An Aspire database integration retries and traces unless told not to, and the
                    // Npgsql tracing extension is called like the provider's own registration.
                    if (simple.StartsWith("Aspire", StringComparison.Ordinal) && name.StartsWith("Add", StringComparison.Ordinal)
                        && name.EndsWith("DbContext", StringComparison.Ordinal))
                    {
                        retry = record = new[] { Database };
                    }
                    else if (name == "AddNpgsql" && simple.StartsWith("TracerProvider", StringComparison.Ordinal))
                    {
                        record = new[] { Database };
                    }

                    if (retry is not null)
                    {
                        retries.UnionWith(retry);
                        wiring.Found++;
                    }

                    if (record is not null)
                    {
                        records.UnionWith(record);
                        wiring.Found++;
                    }
                }
            }

            if (retries.Count == 0 && records.Count == 0)
            {
                continue;
            }

            foreach (string covered in Covered(assembly.Name, references))
            {
                Into(wiring.retried, covered).UnionWith(retries);
                Into(wiring.observed, covered).UnionWith(records);
            }
        }

        return wiring;
    }

    /// <summary>The assembly, the hosts that use it, and everything those reference.</summary>
    private static HashSet<string> Covered(string from, Dictionary<string, List<string>> references)
    {
        HashSet<string> hosts = new HashSet<string>(StringComparer.Ordinal) { from };
        bool grew = true;

        while (grew)
        {
            grew = false;

            foreach (KeyValuePair<string, List<string>> pair in references)
            {
                if (!hosts.Contains(pair.Key) && pair.Value.Any(hosts.Contains))
                {
                    grew = hosts.Add(pair.Key) || grew;
                }
            }
        }

        HashSet<string> covered = new HashSet<string>(hosts, StringComparer.Ordinal);
        Queue<string> work = new Queue<string>(hosts);

        while (work.Count > 0)
        {
            foreach (string reference in references[work.Dequeue()])
            {
                if (covered.Add(reference))
                {
                    work.Enqueue(reference);
                }
            }
        }

        return covered;
    }

    private static SortedSet<string> Into(Dictionary<string, SortedSet<string>> map, string key)
    {
        if (!map.TryGetValue(key, out SortedSet<string>? set))
        {
            map[key] = set = new SortedSet<string>(StringComparer.Ordinal);
        }

        return set;
    }
}
