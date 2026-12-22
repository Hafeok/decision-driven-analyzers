using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using DecisionDriven.Analyzers.Facts;
using DecisionDriven.Report.Acts;
using DecisionDriven.Report.Metadata;

namespace DecisionDriven.Report.Facts;

/// <summary>
/// <c>decisiondriven-report facts</c>: writes the facts file the measured rules read.
/// </summary>
/// <remarks>
/// <para>
/// <c>MeasuredRules.FactsComeFromBuiltAssemblies</c>. The analyzers report what a host computed and
/// never compute it (<c>MeasuredRules.FactsArriveAsAnAdditionalFile</c>); this is that host. It
/// reads built assemblies as metadata, as the report does, and so it builds nothing, restores
/// nothing and runs nothing.
/// </para>
/// <para>
/// The exit code says whether the facts could be written, never what they are: 0 written, 2 a
/// command line that could not be understood, 1 inputs that could not be read. What the facts mean
/// for a build is decided where the tolerance is, in the compilation.
/// </para>
/// </remarks>
internal static class FactsCommand
{
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(500);

    internal static int Start(IReadOnlyList<string> args)
    {
        (FactsOptions? options, string? error) = FactsOptions.Parse(args);

        if (options is null)
        {
            if (!string.IsNullOrEmpty(error))
            {
                Console.Error.WriteLine(error);
            }

            Console.Error.Write(FactsOptions.Usage);
            return string.IsNullOrEmpty(error) ? 0 : 2;
        }

        using CancellationTokenSource stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, pressed) =>
        {
            pressed.Cancel = true;
            stop.Cancel();
        };

        return Run(options, Console.Out, Console.Error, stop.Token);
    }

    /// <summary>Writes the facts once, or until cancelled under <c>--watch</c>.</summary>
    internal static int Run(FactsOptions options, TextWriter output, TextWriter errors, CancellationToken stop)
    {
        int result = Once(options, output, errors);

        if (!options.Watch)
        {
            return result;
        }

        string seen = Stamp(options);

        while (!stop.WaitHandle.WaitOne(Poll))
        {
            string now = Stamp(options);
            if (now == seen)
            {
                continue;
            }

            // A build writes its assemblies one after another. Wait until a poll passes with
            // nothing changing, so the facts are about one build and not half of one.
            seen = now;
            while (!stop.WaitHandle.WaitOne(Poll) && (now = Stamp(options)) != seen)
            {
                seen = now;
            }

            try
            {
                Once(options, output, errors);
            }
            catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
            {
                // Still being written. The next change is seen by the next poll.
                errors.WriteLine("Not readable yet: " + e.Message);
                seen = string.Empty;
            }
        }

        return 0;
    }

    private static int Once(FactsOptions options, TextWriter output, TextWriter errors)
    {
        List<LoadedAssembly> assemblies = new List<LoadedAssembly>();

        try
        {
            foreach (string path in Expand(options.Assemblies, errors))
            {
                if (LoadedAssembly.Open(path) is not { } assembly)
                {
                    continue;
                }

                // One copy of each assembly: build output carries copies of what it references.
                if (assemblies.Any(existing => existing.Name == assembly.Name))
                {
                    assembly.Dispose();
                    continue;
                }

                assemblies.Add(assembly);
            }

            if (assemblies.Count == 0)
            {
                errors.WriteLine("No assembly could be read from " + string.Join(", ", options.Assemblies) + ".");
                return 1;
            }

            FactsFile facts = new FactsFile();
            HashSet<string> baseline = new HashSet<string>(StringComparer.Ordinal);

            if (options.Baseline is { } baselinePath)
            {
                if (!File.Exists(baselinePath) || FactsFile.Parse(File.ReadAllText(baselinePath)) is not { } earlier)
                {
                    errors.WriteLine("Not a facts file: " + baselinePath);
                    return 1;
                }

                facts.Baseline = earlier.Baseline ?? Path.GetFileName(baselinePath);
                foreach (SiteFact site in earlier.Sites)
                {
                    baseline.Add(UnusedMembers.Key(site.Measure, site.Assembly, site.Symbol));
                }
            }

            foreach (LoadedAssembly assembly in assemblies.OrderBy(a => a.Name, StringComparer.Ordinal))
            {
                int before = facts.Sources.Count;
                facts.Sources.AddRange(SourceRecords.Of(assembly, options.Repository).OrderBy(s => s.Path, StringComparer.Ordinal));

                if (facts.Sources.Count == before)
                {
                    // Said, because the analyzers will call every file of this assembly changed.
                    errors.WriteLine(assembly.Name + " has no portable PDB with source checksums; its facts will read as stale.");
                }
            }

            UnusedMembers.Compute(assemblies, facts, baseline);
            Seam.Compute(assemblies, facts, baseline);

            ActProposal.Reading reading = ActProposal.Compute(assemblies, options.Declared);

            if (ActMeasures.ActsToMeasure(reading, options, errors) is not { } acts)
            {
                return 1;
            }

            HashSet<string> handsOver = new HashSet<string>(
                reading.Distance.Where(pair => pair.Value <= options.Within).Select(pair => pair.Key),
                StringComparer.Ordinal);

            ActMeasures.Compute(assemblies, facts, baseline, acts, handsOver, reading, Wiring.Read(assemblies), options);

            if (!ErrorLog.Apply(options.ErrorLogs, facts, baseline, errors))
            {
                return 1;
            }

            string text = facts.Write();
            string target = Path.GetFullPath(options.Out);

            // Left alone when nothing changed, so a build that takes the file as an input is not
            // told to run again by a host that found what it found last time.
            if (!File.Exists(target) || File.ReadAllText(target) != text)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target, text);
            }

            foreach (MeasureFact measure in facts.Measures)
            {
                output.WriteLine(
                    measure.Measure + "  " + measure.Assembly + "  "
                    + measure.Sites.ToString(System.Globalization.CultureInfo.InvariantCulture) + " of "
                    + measure.Opportunities.ToString(System.Globalization.CultureInfo.InvariantCulture) + ", "
                    + measure.Unknown.ToString(System.Globalization.CultureInfo.InvariantCulture) + " unknown");
            }

            output.WriteLine(target);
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

    /// <summary>What the inputs look like now: every assembly's path, size and time of writing.</summary>
    private static string Stamp(FactsOptions options)
    {
        List<string> parts = new List<string>();

        foreach (string path in Expand(options.Assemblies, TextWriter.Null))
        {
            try
            {
                FileInfo file = new FileInfo(path);
                parts.Add(path + "|" + file.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|" + file.LastWriteTimeUtc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (IOException)
            {
                parts.Add(path + "|?");
            }
        }

        return string.Join("\n", parts);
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
