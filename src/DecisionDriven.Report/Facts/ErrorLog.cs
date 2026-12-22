using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using DecisionDriven.Analyzers.Facts;

namespace DecisionDriven.Report.Facts;

/// <summary>
/// The act rules' own counts, read from the error logs the compiler wrote.
/// </summary>
/// <remarks>
/// <para>
/// <c>MeasuredRules.RulesReportTheActFacts</c>. DD0032 says, once per measure and assembly, how
/// many acts an act rule asked its question of and which it found. The compiler writes it to its
/// error log (SARIF) with the numbers in the finding's properties. Where a log has a count for a
/// measure and an assembly, that count is the measure: what this command read from the built
/// assembly for the same pair is dropped, so that a tolerance gates on the rule's reading.
/// </para>
/// <para>
/// Nothing is built to get a log. A log from another build than the assemblies read is not
/// detected here; the sites it names are still checked against the source records, as every site is.
/// </para>
/// </remarks>
internal static class ErrorLog
{
    private const string ActFacts = "DD0032";

    /// <summary>Replaces what was computed with what the rules counted. Returns false, having said why, when a log cannot be read.</summary>
    internal static bool Apply(IReadOnlyList<string> paths, FactsFile facts, ISet<string> baseline, TextWriter errors)
    {
        foreach (string path in paths)
        {
            IEnumerable<string> files = Directory.Exists(path)
                ? Directory.EnumerateFiles(path, "*.sarif", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)
                : new[] { path };

            foreach (string file in files)
            {
                if (!File.Exists(file) || !Read(file, facts, baseline))
                {
                    errors.WriteLine("Not an error log: " + file);
                    return false;
                }
            }
        }

        return true;
    }

    private static bool Read(string file, FactsFile facts, ISet<string> baseline)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(file));

            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("runs", out JsonElement runs) || runs.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            foreach (JsonElement run in runs.EnumerateArray())
            {
                if (!run.TryGetProperty("results", out JsonElement results) || results.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (JsonElement result in results.EnumerateArray())
                {
                    if (result.TryGetProperty("ruleId", out JsonElement rule) && rule.GetString() == ActFacts
                        && result.TryGetProperty("properties", out JsonElement properties)
                        && properties.TryGetProperty("customProperties", out JsonElement said))
                    {
                        Take(said, facts, baseline);
                    }
                }
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static void Take(JsonElement said, FactsFile facts, ISet<string> baseline)
    {
        string? measure = Text(said, "measure");
        string? assembly = Text(said, "assembly");

        if (measure is null || assembly is null
            || !int.TryParse(Text(said, "sites"), NumberStyles.None, CultureInfo.InvariantCulture, out int sites)
            || !int.TryParse(Text(said, "opportunities"), NumberStyles.None, CultureInfo.InvariantCulture, out int opportunities))
        {
            return;
        }

        facts.Measures.RemoveAll(fact => fact.Measure == measure && fact.Assembly == assembly);
        facts.Sites.RemoveAll(site => site.Measure == measure && site.Assembly == assembly);
        facts.Measures.Add(new MeasureFact(measure, assembly, sites, opportunities, 0));

        foreach (JsonProperty property in said.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            if (!property.Name.StartsWith("site.", StringComparison.Ordinal) || property.Value.GetString() is not { } value)
            {
                continue;
            }

            int tab = value.IndexOf('\t');

            if (tab > 0)
            {
                string symbol = value.Substring(0, tab);
                facts.Sites.Add(new SiteFact(
                    measure,
                    assembly,
                    isNew: !baseline.Contains(UnusedMembers.Key(measure, assembly, symbol)),
                    symbol,
                    value.Substring(tab + 1)));
            }
        }
    }

    private static string? Text(JsonElement said, string name) =>
        said.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
