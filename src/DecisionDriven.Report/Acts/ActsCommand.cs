using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DecisionDriven.Analyzers.Rules;
using DecisionDriven.Report.Metadata;

namespace DecisionDriven.Report.Acts;

/// <summary>
/// <c>decisiondriven-report acts</c>: proposes the acts of the assemblies it is given.
/// </summary>
/// <remarks>
/// <c>Acts.ActsAreProposedFromWhatWasBuilt</c>. It writes one list for each assembly that has a
/// proposed act, and no list it writes cites a decision. A list that cites none declares nothing
/// (<c>Acts.ActsAreListed</c>), so running this changes no build: a person reads the list, strikes
/// what is not an act, and adds the decision line. The exit code says whether the lists could be
/// written, never what is in them.
/// </remarks>
internal static class ActsCommand
{
    internal const string Usage =
        "usage: decisiondriven-report acts --assembly <file-or-directory> [--assembly ...] [--out <directory>]\n"
        + "                                  [--within <contracts>] [--declarations <file>]\n"
        + "\n"
        + "  --assembly  a built assembly, or a directory whose *.dll are read; repeat for more\n"
        + "  --out       the directory the lists are written to, one <assembly>.ddacts each (default: artifacts/acts)\n"
        + "  --within    how many contracts may stand between an act and its nearest write (default: 1);\n"
        + "              a method further away is written as a comment\n"
        + "  --declarations  a declarations file; a store or integration it names is a write outside the process\n";

    /// <summary>
    /// How far from its write a method may be and still be proposed, unless the command line says.
    /// </summary>
    /// <remarks>
    /// One contract is the method that hands a thing to a store. Further away, the write belongs to
    /// an act the method calls, and where every service is behind a contract that is most methods.
    /// </remarks>
    internal const int DefaultWithin = 1;

    internal static int Start(IReadOnlyList<string> args) => Run(args, Console.Out, Console.Error);

    internal static int Run(IReadOnlyList<string> args, TextWriter output, TextWriter errors)
    {
        List<string> inputs = new List<string>();
        string outDirectory = Path.Combine("artifacts", "acts");
        int within = DefaultWithin;
        Facts.Declarations declared = Facts.Declarations.None;

        for (int i = 0; i < args.Count; i++)
        {
            if (args[i] is "-h" or "--help")
            {
                output.Write(Usage);
                return 0;
            }

            if (i + 1 >= args.Count || args[i] is not ("--assembly" or "--out" or "--within" or "--declarations"))
            {
                errors.WriteLine(i + 1 >= args.Count ? args[i] + " needs a value." : "Unknown option: " + args[i]);
                errors.Write(Usage);
                return 2;
            }

            if (args[i] == "--assembly")
            {
                inputs.Add(args[++i]);
            }
            else if (args[i] == "--out")
            {
                outDirectory = args[++i];
            }
            else if (args[i] == "--declarations")
            {
                string file = args[++i];
                (Facts.Declarations? read, string? unread) = File.Exists(file)
                    ? Facts.Declarations.Parse(File.ReadAllText(file))
                    : (null, "no such file");

                if (read is null)
                {
                    errors.WriteLine("Not a declarations file: " + file + ": " + unread + ".");
                    return 2;
                }

                declared = read;
            }
            else if (!int.TryParse(args[++i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out within))
            {
                errors.WriteLine("--within needs a whole number, and got " + args[i] + ".");
                errors.Write(Usage);
                return 2;
            }
        }

        if (inputs.Count == 0)
        {
            errors.WriteLine("No --assembly was given.");
            errors.Write(Usage);
            return 2;
        }

        List<LoadedAssembly> assemblies = new List<LoadedAssembly>();

        try
        {
            foreach (string path in Expand(inputs, errors))
            {
                if (LoadedAssembly.Open(path) is not { } assembly)
                {
                    continue;
                }

                if (assemblies.Any(existing => existing.Name == assembly.Name))
                {
                    assembly.Dispose();
                    continue;
                }

                assemblies.Add(assembly);
            }

            if (assemblies.Count == 0)
            {
                errors.WriteLine("No assembly could be read from " + string.Join(", ", inputs) + ".");
                return 1;
            }

            ActProposal.Reading reading = ActProposal.Compute(assemblies, declared);
            Directory.CreateDirectory(outDirectory);

            foreach (IGrouping<string, ActProposal.Proposed> group in reading.Acts.GroupBy(act => act.Assembly, StringComparer.Ordinal))
            {
                File.WriteAllText(Path.Combine(outDirectory, group.Key + ".ddacts"), Render(group.Key, group.ToList(), within));
            }

            int near = reading.Acts.Count(act => act.Contracts <= within);
            string contracts = within.ToString(System.Globalization.CultureInfo.InvariantCulture) + (within == 1 ? " contract" : " contracts");

            output.WriteLine(
                near + " acts proposed of " + reading.Candidates + " methods in " + assemblies.Count
                + " assemblies; " + (reading.Acts.Count - near) + " more are on a boundary and further than " + contracts
                + " from a write, and are left as comments; " + reading.ReachAWrite
                + " reach a write outside the process. Lists in " + outDirectory + ".");

            return 0;
        }
        finally
        {
            foreach (LoadedAssembly assembly in assemblies)
            {
                assembly.Dispose();
            }
        }
    }

    /// <summary>A list as it is written: a proposal, with no decision line.</summary>
    internal static string Render(string assembly, IReadOnlyList<ActProposal.Proposed> acts, int within)
    {
        StringBuilder text = new StringBuilder()
            .Append(ActList.Header).Append('\n')
            .Append("# The acts proposed for ").Append(assembly).Append(", from what was built.\n")
            .Append("# A proposal: it declares nothing until a person adds the line\n")
            .Append("#   ").Append(ActList.DecisionPrefix).Append("<Set>.<Key>\n")
            .Append("# naming the decision that says these are the acts. Strike what is not an act first.\n")
            .Append("# A commented method reaches a write only through more than ")
            .Append(within.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Append(within == 1 ? " contract" : " contracts")
            .Append(": uncomment it if the write is its own.\n");

        foreach (ActProposal.Proposed act in acts)
        {
            foreach (string id in act.Ids)
            {
                text.Append(act.Contracts > within ? "# " : string.Empty).Append(id).Append('\t').Append(act.Boundary).Append("; writes ").Append(string.Join(", ", act.Writes));

                if (act.Contracts > 0)
                {
                    text.Append("; through ").Append(act.Contracts.ToString(System.Globalization.CultureInfo.InvariantCulture))
                        .Append(act.Contracts == 1 ? " contract" : " contracts");
                }

                text.Append('\n');
            }
        }

        return text.ToString();
    }

    private static IEnumerable<string> Expand(IEnumerable<string> inputs, TextWriter errors)
    {
        foreach (string input in inputs)
        {
            if (Directory.Exists(input))
            {
                foreach (string file in Directory.EnumerateFiles(input, "*.dll").OrderBy(f => f, StringComparer.Ordinal))
                {
                    yield return file;
                }
            }
            else if (File.Exists(input))
            {
                yield return input;
            }
            else
            {
                errors.WriteLine("Not found: " + input);
            }
        }
    }
}
