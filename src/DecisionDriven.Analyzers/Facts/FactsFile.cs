using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DecisionDriven.Analyzers.Facts;

/// <summary>
/// What a host computed about a solution, as the analyzers read it and the host writes it.
/// </summary>
/// <remarks>
/// <para>
/// <c>MeasuredRules.FactsArriveAsAnAdditionalFile</c>. One format, read here and written by the
/// facts host from this same file, so the two cannot disagree about it. The contract is
/// <c>docs/rules/facts-input.md</c>.
/// </para>
/// <para>
/// Line-based and tab-separated, because the analyzer assembly may depend on nothing but Roslyn
/// (<c>BuildTimeDependencies.RoslynPinnedToLowestSupported</c>) and so has no JSON reader. A line
/// that is not understood is skipped: a newer host may say more than this reader knows.
/// </para>
/// </remarks>
internal sealed class FactsFile
{
    /// <summary>The first line of every facts file.</summary>
    internal const string Header = "ddfacts\t1";

    /// <summary>The baseline the sites were compared with, or null when there was none.</summary>
    internal string? Baseline { get; set; }

    internal List<MeasureFact> Measures { get; } = new List<MeasureFact>();

    internal List<SiteFact> Sites { get; } = new List<SiteFact>();

    internal List<SourceFact> Sources { get; } = new List<SourceFact>();

    /// <summary>What to do about a site of a measure, by measure id.</summary>
    internal Dictionary<string, string> Decide { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Reads a facts file, or returns null when the text is not one.</summary>
    internal static FactsFile? Parse(string text)
    {
        string[] lines = text.Split('\n');

        if (lines.Length == 0 || lines[0].TrimEnd('\r') != Header)
        {
            return null;
        }

        FactsFile facts = new FactsFile();

        for (int i = 1; i < lines.Length; i++)
        {
            string[] fields = lines[i].TrimEnd('\r').Split('\t');

            switch (fields[0])
            {
                case "baseline" when fields.Length == 2:
                    facts.Baseline = fields[1];
                    break;

                case "decide" when fields.Length == 3:
                    facts.Decide[fields[1]] = fields[2];
                    break;

                case "source" when fields.Length == 5:
                    facts.Sources.Add(new SourceFact(fields[1], fields[2], fields[3], fields[4]));
                    break;

                case "measure" when fields.Length == 6
                    && Count(fields[3]) is { } sites
                    && Count(fields[4]) is { } opportunities
                    && Count(fields[5]) is { } unknown:
                    facts.Measures.Add(new MeasureFact(fields[1], fields[2], sites, opportunities, unknown));
                    break;

                case "site" when fields.Length == 6 && fields[3] is "new" or "base":
                    facts.Sites.Add(new SiteFact(fields[1], fields[2], fields[3] == "new", fields[4], fields[5]));
                    break;
            }
        }

        return facts;
    }

    /// <summary>Writes the file. Ordered, so that the same facts are the same bytes.</summary>
    internal string Write()
    {
        StringBuilder builder = new StringBuilder();
        builder.Append(Header).Append('\n');

        if (Baseline is not null)
        {
            Line(builder, "baseline", Baseline);
        }

        foreach (string measure in Sorted(Decide.Keys))
        {
            Line(builder, "decide", measure, Decide[measure]);
        }

        Sources.Sort((left, right) => string.CompareOrdinal(left.Assembly + "\t" + left.Path, right.Assembly + "\t" + right.Path));
        foreach (SourceFact source in Sources)
        {
            Line(builder, "source", source.Assembly, source.Algorithm, source.Checksum, source.Path);
        }

        Measures.Sort((left, right) => string.CompareOrdinal(left.Measure + "\t" + left.Assembly, right.Measure + "\t" + right.Assembly));
        foreach (MeasureFact measure in Measures)
        {
            Line(builder, "measure", measure.Measure, measure.Assembly, Text(measure.Sites), Text(measure.Opportunities), Text(measure.Unknown));
        }

        Sites.Sort((left, right) => string.CompareOrdinal(
            left.Measure + "\t" + left.Assembly + "\t" + left.Symbol,
            right.Measure + "\t" + right.Assembly + "\t" + right.Symbol));
        foreach (SiteFact site in Sites)
        {
            Line(builder, "site", site.Measure, site.Assembly, site.IsNew ? "new" : "base", site.Symbol, site.Finding);
        }

        return builder.ToString();
    }

    private static void Line(StringBuilder builder, params string[] fields)
    {
        for (int i = 0; i < fields.Length; i++)
        {
            if (i > 0)
            {
                builder.Append('\t');
            }

            // A tab or a line break inside a field would end it.
            builder.Append(fields[i].Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '));
        }

        builder.Append('\n');
    }

    private static List<string> Sorted(IEnumerable<string> values)
    {
        List<string> sorted = new List<string>(values);
        sorted.Sort(StringComparer.Ordinal);
        return sorted;
    }

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static int? Count(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : null;
}

/// <summary>
/// One measure in one assembly (<c>MeasuredRules.MeasuredRuleCountsSitesOverOpportunities</c>).
/// </summary>
internal sealed class MeasureFact
{
    internal MeasureFact(string measure, string assembly, int sites, int opportunities, int unknown)
    {
        Measure = measure;
        Assembly = assembly;
        Sites = sites;
        Opportunities = opportunities;
        Unknown = unknown;
    }

    internal string Measure { get; }

    internal string Assembly { get; }

    internal int Sites { get; }

    internal int Opportunities { get; }

    /// <summary>What the host could not decide. Counted apart, never as zero.</summary>
    internal int Unknown { get; }

    /// <summary>Sites over opportunities, between 0 and 1. Zero when there was no opportunity.</summary>
    internal double Value => Opportunities == 0 ? 0 : Math.Min(1.0, (double)Sites / Opportunities);
}

/// <summary>One site a measure counts, by the documentation id of the symbol it is at.</summary>
internal sealed class SiteFact
{
    internal SiteFact(string measure, string assembly, bool isNew, string symbol, string finding)
    {
        Measure = measure;
        Assembly = assembly;
        IsNew = isNew;
        Symbol = symbol;
        Finding = finding;
    }

    internal string Measure { get; }

    internal string Assembly { get; }

    /// <summary>False when the site was there at the baseline. True with no baseline.</summary>
    internal bool IsNew { get; }

    /// <summary>The documentation comment id, <c>M:Ns.Type.Member(System.Int32)</c>.</summary>
    internal string Symbol { get; }

    /// <summary>What was found, as the first sentence of a message.</summary>
    internal string Finding { get; }
}

/// <summary>
/// One file an assembly's facts were computed from (<c>MeasuredRules.StaleFactsAreUnknown</c>).
/// </summary>
internal sealed class SourceFact
{
    internal SourceFact(string assembly, string algorithm, string checksum, string path)
    {
        Assembly = assembly;
        Algorithm = algorithm;
        Checksum = checksum;
        Path = path;
    }

    internal string Assembly { get; }

    /// <summary>The checksum algorithm, as the compiler names it: <c>Sha256</c> or <c>Sha1</c>.</summary>
    internal string Algorithm { get; }

    /// <summary>The compiler's checksum of the file, in lower-case hexadecimal.</summary>
    internal string Checksum { get; }

    /// <summary>The file's full path, with <c>/</c> as the separator.</summary>
    internal string Path { get; }

    /// <summary>A checksum as the facts write it.</summary>
    internal static string Hex(IEnumerable<byte> bytes)
    {
        StringBuilder builder = new StringBuilder();

        foreach (byte value in bytes)
        {
            builder.Append(value.ToString("x2", CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }

    /// <summary>A path as the facts write it.</summary>
    internal static string Normalise(string path) => path.Replace('\\', '/');

    /// <summary>
    /// True for a file the facts leave out: one a build wrote, which changes without anyone
    /// changing it.
    /// </summary>
    internal static bool IsBuildOutput(string path)
    {
        string normalised = Normalise(path);

        return normalised.Length == 0
            || normalised.Contains("/obj/")
            || normalised.Contains("/bin/")
            || normalised.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            || normalised.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase);
    }
}
