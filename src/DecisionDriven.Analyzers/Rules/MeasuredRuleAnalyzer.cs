using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Threading;
using DecisionDriven.Analyzers.Facts;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace DecisionDriven.Analyzers.Rules;

/// <summary>
/// DD0029, DD0030 and DD0031: what a host measured, reported against the tolerance a decision set.
/// </summary>
/// <remarks>
/// <para>
/// <c>MeasuredRules.FactsArriveAsAnAdditionalFile</c>. This analyzer computes nothing. A host read
/// the solution and wrote what it found; this reports each site at the symbol it is about, so a
/// measure over the whole solution is in the editor while the code is written.
/// </para>
/// <para>
/// <c>MeasuredRules.SeverityComesFromTheTolerance</c>. A site has no severity of its own: it takes
/// one from the tolerance that covers its assembly, and with none it is not reported.
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MeasuredRuleAnalyzer : DiagnosticAnalyzer
{
    private const string FactsMetadata = "build_metadata.AdditionalFiles.DdFacts";

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.MeasuredSite, Descriptors.MeasureOutsideTolerance, Descriptors.FactsMissing);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);

        context.RegisterCompilationStartAction(start =>
        {
            Tolerances tolerances = Tolerances.Read(start.Compilation);

            // No decision sets a tolerance, so nothing here has a severity.
            if (tolerances.None || start.Compilation.AssemblyName is not { } assembly)
            {
                return;
            }

            Reading reading = Reading.From(start.Options, assembly, tolerances, start.CancellationToken);

            if (reading.Sites.Count > 0)
            {
                start.RegisterSymbolAction(
                    symbol => ReportSites(symbol, reading),
                    SymbolKind.NamedType,
                    SymbolKind.Method,
                    SymbolKind.Property,
                    SymbolKind.Field,
                    SymbolKind.Event);
            }

            start.RegisterCompilationEndAction(end => ReportAssembly(end, reading, tolerances, assembly));
        });
    }

    private static void ReportSites(SymbolAnalysisContext context, Reading reading)
    {
        if (context.Symbol.GetDocumentationCommentId() is not { } id
            || !reading.Sites.TryGetValue(id, out List<(SiteFact Site, Governed Measure)>? sites)
            || context.Symbol.Locations.Length == 0
            || context.Symbol.Locations[0].SourceTree is not { } tree
            || Markers.Has(context.Symbol, Markers.DesignDecision)
            || (context.Symbol.ContainingType is { } containing && Markers.Has(containing, Markers.DesignDecision)))
        {
            return;
        }

        // MeasuredRules.StaleFactsAreUnknown: the file has changed since the host read it.
        if (!reading.IsFresh(tree, context.CancellationToken))
        {
            return;
        }

        foreach ((SiteFact site, Governed measure) in sites)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.MeasuredSite,
                context.Symbol.Locations[0],
                measure.Severity(site),
                additionalLocations: null,
                properties: null,
                site.Finding,
                measure.Describe(),
                reading.Facts.Decide.TryGetValue(site.Measure, out string? decide) ? decide : "remove the site"));
        }
    }

    private static void ReportAssembly(CompilationAnalysisContext context, Reading reading, Tolerances tolerances, string assembly)
    {
        int changed = reading.Changed(context.Compilation, context.CancellationToken);

        foreach (Tolerances.Entry binding in tolerances.Binding(assembly))
        {
            string measure = binding.Tolerance.Measure;

            if (!reading.Measures.TryGetValue(measure, out Governed? governed))
            {
                // MeasuredRules.MissingFactsAreSaid.
                context.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.FactsMissing,
                    Location.None,
                    $"'{binding.Decision}' sets a tolerance on '{measure}' in '{assembly}', and this build was given no facts for it",
                    "run the facts host over the solution before the build, so that the measure is computed"));
            }
            else if (changed > 0)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.FactsMissing,
                    Location.None,
                    $"'{binding.Decision}' sets a tolerance on '{measure}' in '{assembly}', and the facts for it are stale: "
                        + $"{changed.ToString(CultureInfo.InvariantCulture)} of the assembly's files changed after they were computed",
                    "run the facts host again, or leave it running so that it follows the changes"));
            }
            else if (governed.Outside && !governed.IsZero)
            {
                // MeasuredRules.SeverityComesFromTheTolerance: the assembly is reported once.
                context.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.MeasureOutsideTolerance,
                    Location.None,
                    $"'{assembly}' is outside its tolerance on '{measure}': {governed.Describe()}",
                    reading.Facts.Decide.TryGetValue(measure, out string? decide) ? decide : "remove sites until the measure is inside the tolerance"));
            }
        }
    }

    /// <summary>One measure in this assembly, with the tolerance that governs it.</summary>
    private sealed class Governed
    {
        private readonly MeasureFact fact;
        private readonly Tolerances.Entry tolerance;
        private readonly bool baseline;

        internal Governed(MeasureFact fact, Tolerances.Entry tolerance, bool baseline)
        {
            this.fact = fact;
            this.tolerance = tolerance;
            this.baseline = baseline;
        }

        private bool Accepted => tolerance.Acceptance == Tolerances.Acceptance.Accepted;

        /// <summary>True when an accepted tolerance is exceeded.</summary>
        internal bool Outside => Accepted && tolerance.Exceeded(fact.Value);

        /// <summary>
        /// True for a maximum of zero. Every site is then an error where it is, and the assembly is
        /// not reported a second time for having them.
        /// </summary>
        internal bool IsZero => tolerance.Tolerance.IsMax && tolerance.Tolerance.Value <= 0;

        /// <summary><c>MeasuredRules.SeverityComesFromTheTolerance</c> and <c>NewSitesAreErrorsOverTolerance</c>.</summary>
        internal DiagnosticSeverity Severity(SiteFact site)
        {
            if (!Accepted)
            {
                return DiagnosticSeverity.Warning;
            }

            if (IsZero)
            {
                return DiagnosticSeverity.Error;
            }

            if (!Outside)
            {
                return DiagnosticSeverity.Info;
            }

            return baseline && site.IsNew ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning;
        }

        /// <summary><c>MeasuredRules.MeasuredRulesTakeTheDecisionQuestion</c>: the measure, its value and the decision.</summary>
        internal string Describe()
        {
            string value = fact.Value.ToString("0.###", CultureInfo.InvariantCulture);
            string counts = $"{fact.Sites.ToString(CultureInfo.InvariantCulture)} of {fact.Opportunities.ToString(CultureInfo.InvariantCulture)}";
            string unknown = fact.Unknown > 0 ? $", {fact.Unknown.ToString(CultureInfo.InvariantCulture)} unknown" : string.Empty;
            string standing = Accepted ? string.Empty : ", which is not accepted and does not bind yet";

            return $"'{fact.Measure}' is {value} ({counts}{unknown}) against {tolerance.Tolerance.Bound} {tolerance.Tolerance.ValueText} "
                + $"set by '{tolerance.Decision}'{standing}";
        }
    }

    /// <summary>The facts for this assembly, joined to the tolerances that govern them.</summary>
    private sealed class Reading
    {
        private readonly Dictionary<string, SourceFact> sources = new Dictionary<string, SourceFact>(StringComparer.OrdinalIgnoreCase);

        private readonly ConcurrentDictionary<SyntaxTree, bool> fresh = new ConcurrentDictionary<SyntaxTree, bool>();

        private Reading(FactsFile facts)
        {
            Facts = facts;
        }

        internal FactsFile Facts { get; }

        /// <summary>By measure id.</summary>
        internal Dictionary<string, Governed> Measures { get; } = new Dictionary<string, Governed>(StringComparer.Ordinal);

        /// <summary>By documentation id.</summary>
        internal Dictionary<string, List<(SiteFact Site, Governed Measure)>> Sites { get; } =
            new Dictionary<string, List<(SiteFact, Governed)>>(StringComparer.Ordinal);

        internal static Reading From(AnalyzerOptions options, string assembly, Tolerances tolerances, CancellationToken cancellationToken)
        {
            FactsFile merged = new FactsFile();

            foreach (AdditionalText file in options.AdditionalFiles)
            {
                if (options.AnalyzerConfigOptionsProvider.GetOptions(file).TryGetValue(FactsMetadata, out string? kind)
                    && kind is { Length: > 0 }
                    && file.GetText(cancellationToken) is { } text
                    && FactsFile.Parse(text.ToString()) is { } facts)
                {
                    merged.Baseline ??= facts.Baseline;
                    merged.Measures.AddRange(facts.Measures);
                    merged.Sites.AddRange(facts.Sites);
                    merged.Sources.AddRange(facts.Sources);

                    foreach (KeyValuePair<string, string> decide in facts.Decide)
                    {
                        merged.Decide[decide.Key] = decide.Value;
                    }
                }
            }

            Reading reading = new Reading(merged);

            foreach (SourceFact source in merged.Sources)
            {
                if (string.Equals(source.Assembly, assembly, StringComparison.Ordinal))
                {
                    reading.sources[source.Path] = source;
                }
            }

            foreach (MeasureFact measure in merged.Measures)
            {
                if (string.Equals(measure.Assembly, assembly, StringComparison.Ordinal)
                    && tolerances.For(measure.Measure, assembly) is { } tolerance)
                {
                    reading.Measures[measure.Measure] = new Governed(measure, tolerance, merged.Baseline is not null);
                }
            }

            foreach (SiteFact site in merged.Sites)
            {
                if (string.Equals(site.Assembly, assembly, StringComparison.Ordinal)
                    && reading.Measures.TryGetValue(site.Measure, out Governed? governed))
                {
                    if (!reading.Sites.TryGetValue(site.Symbol, out List<(SiteFact, Governed)>? at))
                    {
                        reading.Sites[site.Symbol] = at = new List<(SiteFact, Governed)>();
                    }

                    at.Add((site, governed));
                }
            }

            return reading;
        }

        /// <summary>True when <paramref name="tree"/> is the text the host read.</summary>
        internal bool IsFresh(SyntaxTree tree, CancellationToken cancellationToken) =>
            fresh.GetOrAdd(tree, candidate =>
            {
                if (!sources.TryGetValue(SourceFact.Normalise(candidate.FilePath), out SourceFact? source))
                {
                    return false;
                }

                SourceText text = candidate.GetText(cancellationToken);

                return string.Equals(text.ChecksumAlgorithm.ToString(), source.Algorithm, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(SourceFact.Hex(text.GetChecksum()), source.Checksum, StringComparison.OrdinalIgnoreCase);
            });

        /// <summary>
        /// How many of the assembly's files are not what the host read: changed, added or removed.
        /// </summary>
        internal int Changed(Compilation compilation, CancellationToken cancellationToken)
        {
            int changed = 0;
            HashSet<string> present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (SyntaxTree tree in compilation.SyntaxTrees)
            {
                if (SourceFact.IsBuildOutput(tree.FilePath))
                {
                    continue;
                }

                present.Add(SourceFact.Normalise(tree.FilePath));

                if (!IsFresh(tree, cancellationToken))
                {
                    changed++;
                }
            }

            foreach (string path in sources.Keys)
            {
                if (!present.Contains(path))
                {
                    changed++;
                }
            }

            return changed;
        }
    }
}
