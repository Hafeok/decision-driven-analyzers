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
        + "\n"
        + "  --assembly  a built assembly, or a directory whose *.dll are read; repeat for more\n"
        + "  --out       the directory the lists are written to, one <assembly>.ddacts each (default: artifacts/acts)\n";

    internal static int Start(IReadOnlyList<string> args) => Run(args, Console.Out, Console.Error);

    internal static int Run(IReadOnlyList<string> args, TextWriter output, TextWriter errors)
    {
        List<string> inputs = new List<string>();
        string outDirectory = Path.Combine("artifacts", "acts");

        for (int i = 0; i < args.Count; i++)
        {
            if (args[i] is "-h" or "--help")
            {
                output.Write(Usage);
                return 0;
            }

            if (i + 1 >= args.Count || args[i] is not ("--assembly" or "--out"))
            {
                errors.WriteLine(i + 1 >= args.Count ? args[i] + " needs a value." : "Unknown option: " + args[i]);
                errors.Write(Usage);
                return 2;
            }

            if (args[i] == "--assembly")
            {
                inputs.Add(args[++i]);
            }
            else
            {
                outDirectory = args[++i];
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

            ActProposal.Reading reading = ActProposal.Compute(assemblies);
            Directory.CreateDirectory(outDirectory);

            foreach (IGrouping<string, ActProposal.Proposed> group in reading.Acts.GroupBy(act => act.Assembly, StringComparer.Ordinal))
            {
                File.WriteAllText(Path.Combine(outDirectory, group.Key + ".ddacts"), Render(group.Key, group.ToList()));
            }

            output.WriteLine(
                reading.Acts.Count + " acts proposed of " + reading.Candidates + " methods in " + assemblies.Count
                + " assemblies; " + reading.ReachAWrite + " reach a write outside the process. Lists in " + outDirectory + ".");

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
    internal static string Render(string assembly, IReadOnlyList<ActProposal.Proposed> acts)
    {
        StringBuilder text = new StringBuilder()
            .Append(ActList.Header).Append('\n')
            .Append("# The acts proposed for ").Append(assembly).Append(", from what was built.\n")
            .Append("# A proposal: it declares nothing until a person adds the line\n")
            .Append("#   ").Append(ActList.DecisionPrefix).Append("<Set>.<Key>\n")
            .Append("# naming the decision that says these are the acts. Strike what is not an act first.\n");

        foreach (ActProposal.Proposed act in acts)
        {
            foreach (string id in act.Ids)
            {
                text.Append(id).Append('\t').Append(act.Boundary).Append("; writes ").Append(string.Join(", ", act.Writes));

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
