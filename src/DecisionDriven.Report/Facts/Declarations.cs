using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DecisionDriven.Report.Facts;

/// <summary>
/// What a solution declares about itself for the act measures: its stores and integrations, its
/// slices, the types that observe and the types that retry, and the numbers of the tolerance
/// arithmetic.
/// </summary>
/// <remarks>
/// <para>
/// <c>MeasuredRules.MeasureInputsAreDeclared</c>. These are facts somebody decides, so they are
/// kept in a file that cites the decision, and not on a command line. The format is
/// <c>dddecl 1</c> on the first line, then lines of words separated by spaces or tabs; a line
/// starting with <c>#</c> is a comment. It is in <c>docs/rules/declarations-input.md</c>.
/// </para>
/// <para>
/// A file that cites no decision is a proposal, as a list of acts is. It is still read, because
/// measuring is not declaring; what it cannot do is raise an expectation. An uptime counts above
/// the default only where its line says it was validated.
/// </para>
/// </remarks>
internal sealed class Declarations
{
    internal const string Header = "dddecl 1";

    internal static readonly Declarations None = new Declarations();

    /// <summary>A store or an integration: something outside the process an act depends on.</summary>
    /// <param name="Kind"><c>store</c> or <c>integration</c>.</param>
    /// <param name="Name">The name findings use for it.</param>
    /// <param name="Prefix">The type or namespace prefix that reaches it.</param>
    /// <param name="Uptime">Its expected uptime, or null where none is declared.</param>
    /// <param name="Validated">True where the uptime was checked against what was observed.</param>
    /// <param name="Retries">True where its client tries again on its own.</param>
    internal sealed record Dependency(string Kind, string Name, string Prefix, double? Uptime, bool Validated, bool Retries);

    /// <summary>The decision the file cites, or null when it is still a proposal.</summary>
    internal string? Decision { get; private set; }

    internal List<Dependency> Dependencies { get; } = new List<Dependency>();

    /// <summary>Namespaces that are each one slice.</summary>
    internal List<string> Slices { get; } = new List<string>();

    /// <summary>Type or namespace prefixes that are observability.</summary>
    internal List<string> Observes { get; } = new List<string>();

    /// <summary>Type or namespace prefixes that are tolerance.</summary>
    internal List<string> Retries { get; } = new List<string>();

    internal double? Uptime { get; private set; }

    internal double? RequiredSuccess { get; private set; }

    internal double? TransientError { get; private set; }

    /// <summary>Reads a file, or returns the line that could not be read.</summary>
    internal static (Declarations? Declarations, string? Error) Parse(string text)
    {
        string[] lines = text.Split('\n');

        if (lines.Length == 0 || lines[0].Trim() != Header)
        {
            return (null, "the first line is not '" + Header + "'");
        }

        Declarations result = new Declarations();

        for (int i = 1; i < lines.Length; i++)
        {
            string line = lines[i].Trim();

            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            string[] words = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

            if (!result.Take(words))
            {
                return (null, "line " + (i + 1).ToString(CultureInfo.InvariantCulture) + " cannot be read: " + line);
            }
        }

        return (result, null);
    }

    /// <summary>The declared store or integration a type reaches: the longest prefix that fits.</summary>
    internal Dependency? For(string type) =>
        Dependencies
            .Where(dependency => Under(type, dependency.Prefix))
            .OrderByDescending(dependency => dependency.Prefix.Length)
            .FirstOrDefault();

    /// <summary>The declared slice a namespace is in, or null where none holds it.</summary>
    internal string? SliceOf(string ns) =>
        Slices.Where(slice => Under(ns, slice)).OrderByDescending(slice => slice.Length).FirstOrDefault();

    /// <summary>True when a name is the prefix or is under it by whole segments, or starts with a prefix that ends in a dot.</summary>
    internal static bool Under(string name, string prefix) =>
        name == prefix
        || (name.StartsWith(prefix, StringComparison.Ordinal)
            && (prefix.EndsWith(".", StringComparison.Ordinal) || name[prefix.Length] is '.' or '+' or '`'));

    private static bool Share(string word, out double share) =>
        double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out share) && share >= 0 && share <= 1;

    private bool Take(string[] words)
    {
        switch (words[0])
        {
            case "decision" when words.Length == 2:
                Decision = words[1];
                return true;

            case "slice" when words.Length == 2:
                Slices.Add(words[1]);
                return true;

            case "observes" when words.Length == 2:
                Observes.Add(words[1]);
                return true;

            case "retries" when words.Length == 2:
                Retries.Add(words[1]);
                return true;

            case "uptime" when words.Length == 2 && Share(words[1], out double uptime):
                Uptime = uptime;
                return true;

            case "required-success" when words.Length == 2 && Share(words[1], out double required):
                RequiredSuccess = required;
                return true;

            case "transient-error" when words.Length == 2 && Share(words[1], out double transient):
                TransientError = transient;
                return true;

            case "store" or "integration" when words.Length >= 3:
                double? declared = null;
                bool validated = false;
                bool retries = false;

                for (int i = 3; i < words.Length; i++)
                {
                    if (words[i] == "uptime" && i + 1 < words.Length && Share(words[i + 1], out double own))
                    {
                        declared = own;
                        i++;
                    }
                    else if (words[i] == "validated" && declared is not null)
                    {
                        validated = true;
                    }
                    else if (words[i] == "retries")
                    {
                        retries = true;
                    }
                    else
                    {
                        return false;
                    }
                }

                Dependencies.Add(new Dependency(words[0], words[1], words[2], declared, validated, retries));
                return true;

            default:
                return false;
        }
    }
}
