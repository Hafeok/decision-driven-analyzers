using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DecisionDriven.Analyzers.Rules;

/// <summary>
/// DD0032: what the act rules counted in this assembly, said once per measure.
/// </summary>
/// <remarks>
/// <para>
/// <c>MeasuredRules.RulesReportTheActFacts</c>. A measure is sites over opportunities, and the rule
/// that reports the sites is the only reader that classifies a write the way the rule does. This
/// analyzer asks each act rule to examine every type that holds acts, with the code the rule
/// itself runs, and counts the acts the question was asked of and the ones the rule found.
/// </para>
/// <para>
/// It says the count as information, at the end of the compilation, with the numbers and the
/// sites in the diagnostic's properties. The compiler writes that to its error log, and the facts
/// command reads it there. An analyzer does no I/O of its own
/// (<c>MeasuredRules.FactsArriveAsAnAdditionalFile</c>), and this keeps it so. An act or a type
/// that cites a decision is left out by the rules, and so it is neither counted nor a site here.
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ActFactsAnalyzer : DiagnosticAnalyzer
{
    internal const string MeasureProperty = "measure";

    internal const string AssemblyProperty = "assembly";

    internal const string SitesProperty = "sites";

    internal const string OpportunitiesProperty = "opportunities";

    /// <summary>The prefix of a site's property: its value is the symbol's id, a tab, and the finding.</summary>
    internal const string SitePrefix = "site.";

    internal const string UnreturnedChange = "acts.unreturned-change";

    internal const string UnstatedOutcome = "acts.unstated-outcome";

    internal const string WriteSpread = "acts.write-spread";

    internal const string MixedConcern = "acts.mixed-concern";

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.ActFacts);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);

        context.RegisterCompilationStartAction(start =>
        {
            ActNamespaces acts = ActNamespaces.Read(start.Compilation, start.Options, start.CancellationToken);

            // Acts.ActsAreDeclared: an assembly that declared no acts has none, and nothing to count.
            if (acts.None)
            {
                return;
            }

            ActSettings settings = ActSettings.Read(start.Options.AnalyzerConfigOptionsProvider.GlobalOptions);
            ActResults results = ActResults.Read(start.Compilation);
            INamedTypeSymbol? argumentException = start.Compilation.GetTypeByMetadataName(UnstatedOutcomeAnalyzer.ArgumentException);

            // DD0025 asks nothing where no result is declared, so there is no count of it either.
            Dictionary<string, Tally> tallies = new Dictionary<string, Tally>(StringComparer.Ordinal)
            {
                [UnreturnedChange] = new Tally(),
                [WriteSpread] = new Tally(),
                [MixedConcern] = new Tally(),
            };

            if (!results.None)
            {
                tallies[UnstatedOutcome] = new Tally();
            }

            start.RegisterSymbolStartAction(
                symbol =>
                {
                    INamedTypeSymbol type = (INamedTypeSymbol)symbol.Symbol;

                    if (!acts.Holds(type) || Markers.Has(type, Markers.DesignDecision))
                    {
                        return;
                    }

                    ActBodies bodies = ActBodies.Collect(symbol, type, settings);

                    symbol.RegisterSymbolEndAction(end =>
                    {
                        CancellationToken cancellation = end.CancellationToken;
                        tallies[UnreturnedChange].Add(UnreturnedChangeAnalyzer.Examine(type, acts, bodies, cancellation));
                        tallies[WriteSpread].Add(WriteSpreadAnalyzer.Examine(type, acts, bodies, cancellation));
                        tallies[MixedConcern].Add(InlineConcernAnalyzer.Examine(type, acts, bodies, cancellation));

                        if (tallies.TryGetValue(UnstatedOutcome, out Tally? outcome))
                        {
                            outcome.Add(UnstatedOutcomeAnalyzer.Examine(type, acts, results, bodies, argumentException, cancellation));
                        }
                    });
                },
                SymbolKind.NamedType);

            start.RegisterCompilationEndAction(end =>
            {
                foreach (KeyValuePair<string, Tally> tally in tallies.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    end.ReportDiagnostic(tally.Value.Said(tally.Key, end.Compilation.AssemblyName ?? string.Empty));
                }
            });
        });
    }

    /// <summary>One measure's count across the compilation, added to from many types at once.</summary>
    private sealed class Tally
    {
        private readonly ConcurrentDictionary<string, string> sites = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        private int opportunities;

        internal void Add(ActCount count)
        {
            Interlocked.Add(ref opportunities, count.Opportunities);

            foreach (ActCount.Finding finding in count.Findings)
            {
                // A symbol is one site however many things the rule says about it; the first is kept.
                if (finding.Symbol.OriginalDefinition.GetDocumentationCommentId() is { } id)
                {
                    sites.TryAdd(id, finding.Text);
                }
            }
        }

        internal Diagnostic Said(string measure, string assembly)
        {
            ImmutableDictionary<string, string?>.Builder properties = ImmutableDictionary.CreateBuilder<string, string?>(StringComparer.Ordinal);
            properties[MeasureProperty] = measure;
            properties[AssemblyProperty] = assembly;
            properties[SitesProperty] = sites.Count.ToString(CultureInfo.InvariantCulture);
            properties[OpportunitiesProperty] = opportunities.ToString(CultureInfo.InvariantCulture);

            int index = 0;

            foreach (KeyValuePair<string, string> site in sites.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                properties[SitePrefix + index.ToString(CultureInfo.InvariantCulture)] = site.Key + "\t" + site.Value;
                index++;
            }

            return Diagnostic.Create(Descriptors.ActFacts, Location.None, properties.ToImmutable(), assembly, measure, sites.Count, opportunities);
        }
    }
}
