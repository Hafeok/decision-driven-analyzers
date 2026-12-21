using System.Collections.Generic;

namespace DecisionDriven.Report.Facts;

/// <summary>
/// The command line of <c>decisiondriven-report facts</c>.
/// </summary>
internal sealed class FactsOptions
{
    internal const string Usage =
        "usage: decisiondriven-report facts --assembly <file-or-directory> [--assembly ...] [--repo <dir>]\n"
        + "                                   [--out <file>] [--baseline <facts-file>] [--watch]\n"
        + "                                   [--acts <file-or-directory>] [--within <contracts>]\n"
        + "\n"
        + "  --assembly  a built assembly, or a directory whose *.dll are read; repeat for more\n"
        + "  --repo      the repository root, for source paths a deterministic build mapped (default: the current directory)\n"
        + "  --out       the facts file to write (default: artifacts/decision-driven.ddfacts)\n"
        + "  --baseline  an earlier facts file; a site that is in it is base, any other is new\n"
        + "  --watch     keep running, and write the facts again whenever an assembly changes\n"
        + "  --acts      a list of acts, or a directory of them; without it the acts measured are the proposed ones\n"
        + "  --within    with no --acts: how many contracts may stand between a proposed act and its write (default: 1)\n";

    internal List<string> Assemblies { get; } = new List<string>();

    internal string Repository { get; private set; } = ".";

    internal string Out { get; private set; } = "artifacts/decision-driven.ddfacts";

    internal string? Baseline { get; private set; }

    internal bool Watch { get; private set; }

    /// <summary>Lists of acts to measure, or empty to measure the proposed ones.</summary>
    internal List<string> Acts { get; } = new List<string>();

    internal int Within { get; private set; } = DecisionDriven.Report.Acts.ActsCommand.DefaultWithin;

    /// <summary>Parses the arguments after <c>facts</c>, or returns the reason they could not be.</summary>
    internal static (FactsOptions? Options, string? Error) Parse(IReadOnlyList<string> args)
    {
        FactsOptions options = new FactsOptions();

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];

            if (arg is "-h" or "--help")
            {
                return (null, string.Empty);
            }

            if (arg is "--watch")
            {
                options.Watch = true;
                continue;
            }

            if (i + 1 >= args.Count)
            {
                return (null, arg + " needs a value.");
            }

            string value = args[++i];

            switch (arg)
            {
                case "--assembly":
                    options.Assemblies.Add(value);
                    break;
                case "--repo":
                    options.Repository = value;
                    break;
                case "--out":
                    options.Out = value;
                    break;
                case "--baseline":
                    options.Baseline = value;
                    break;
                case "--acts":
                    options.Acts.Add(value);
                    break;
                case "--within":
                    if (!int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int within))
                    {
                        return (null, "--within needs a whole number, and got " + value + ".");
                    }

                    options.Within = within;
                    break;
                default:
                    return (null, "Unknown option " + arg + ".");
            }
        }

        if (options.Assemblies.Count == 0)
        {
            return (null, "Nothing to read: give at least one --assembly.");
        }

        return (options, null);
    }
}
