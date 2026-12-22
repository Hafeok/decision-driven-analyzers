using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DecisionDriven.Analyzers.Rules;

/// <summary>
/// DD0025: an act that can change something or fail says how it ended.
/// </summary>
/// <remarks>
/// <para>
/// <c>Acts.ActStatesItsOutcome</c>, tier 1. An act that throws, or that writes and returns a value,
/// returns a declared <c>[ActResult]</c> type, directly or as the <c>T</c> of <c>Task&lt;T&gt;</c>
/// or <c>ValueTask&lt;T&gt;</c>. A bare value, a <c>bool</c> or a null says the act finished and
/// leaves every caller to work out whether it succeeded, was refused or failed.
/// </para>
/// <para>
/// An act that writes and returns nothing is DD0024's finding and is not reported a second time
/// here. An act that neither writes nor throws is a read and is not reported at all.
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UnstatedOutcomeAnalyzer : DiagnosticAnalyzer
{
    internal const string ArgumentException = "System.ArgumentException";

    /// <summary>
    /// Exceptions that are not an outcome of the act.
    /// </summary>
    /// <remarks>
    /// An unreachable branch says the code is wrong, not that the act was refused.
    /// <c>NotImplementedException</c> and <c>NotSupportedException</c> are DD0018's and DD0012's.
    /// </remarks>
    private static readonly string[] NotOutcomes =
    {
        "System.Diagnostics.UnreachableException",
        "System.NotImplementedException",
        "System.NotSupportedException",
    };

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.UnstatedOutcome);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);

        context.RegisterCompilationStartAction(start =>
        {
            ActNamespaces acts = ActNamespaces.Read(start.Compilation, start.Options, start.CancellationToken);
            ActResults results = ActResults.Read(start.Compilation);

            // Acts.ActsAreDeclared and Acts.ActStatesItsOutcome: no acts, or no declared result to
            // return, and there is nothing to hold an act to.
            if (acts.None || results.None)
            {
                return;
            }

            INamedTypeSymbol? argumentException = start.Compilation.GetTypeByMetadataName(ArgumentException);

            ActSettings settings = ActSettings.Read(start.Options.AnalyzerConfigOptionsProvider.GlobalOptions);

            start.RegisterSymbolStartAction(symbol => AnalyzeType(symbol, acts, results, settings, argumentException), SymbolKind.NamedType);
        });
    }

    private static void AnalyzeType(
        SymbolStartAnalysisContext context,
        ActNamespaces acts,
        ActResults results,
        ActSettings settings,
        INamedTypeSymbol? argumentException)
    {
        INamedTypeSymbol type = (INamedTypeSymbol)context.Symbol;

        if (!acts.Holds(type) || Markers.Has(type, Markers.DesignDecision))
        {
            return;
        }

        ActBodies bodies = ActBodies.Collect(context, type, settings);

        context.RegisterSymbolEndAction(end => Examine(type, acts, results, bodies, argumentException, end.CancellationToken).Report(end, Descriptors.UnstatedOutcome));
    }

    /// <summary>What the rule makes of a type's acts (<c>MeasuredRules.RulesReportTheActFacts</c>).</summary>
    internal static ActCount Examine(
        INamedTypeSymbol type,
        ActNamespaces acts,
        ActResults results,
        ActBodies bodies,
        INamedTypeSymbol? argumentException,
        System.Threading.CancellationToken cancellation)
    {
        ActCount count = new ActCount();

        foreach (ISymbol member in type.GetMembers())
        {
            cancellation.ThrowIfCancellationRequested();

            if (member is not IMethodSymbol method
                || !acts.IsAct(method)
                || Markers.Has(method, Markers.DesignDecision)
                || method.Locations.Length == 0)
            {
                continue;
            }

            ActBodies.Summary summary = bodies.Summarise(method);

            // The question is asked of an act that changes something or ends by throwing.
            if (ActCount.Writes(summary) || Throws(summary, argumentException))
            {
                count.Opportunities++;
            }

            if (!results.States(method.ReturnType) && Reason(method, summary, argumentException) is { } reason)
            {
                string returned = ActResults.Nothing(method) ?? $"'{method.ReturnType.ToDisplayString(Display.Format)}'";

                count.Add(
                    method,
                    method.Locations[0],
                    $"'{type.ToDisplayString(Display.Format)}.{method.Name}' {reason} and returns {returned}, which does not say how the act ended",
                    $"return {results.Describe()}, saying whether it succeeded, was refused or failed");
            }
        }

        return count;
    }

    /// <summary>True when the act ends by throwing something that is an outcome.</summary>
    private static bool Throws(ActBodies.Summary summary, INamedTypeSymbol? argumentException)
    {
        foreach (ActBodies.Thrown thrown in summary.Throws)
        {
            if (thrown.Exception is { } exception && IsOutcome(exception, argumentException))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Why <paramref name="method"/> owes an outcome, or null when it does not.</summary>
    private static string? Reason(IMethodSymbol method, ActBodies.Summary summary, INamedTypeSymbol? argumentException)
    {
        foreach (ActBodies.Thrown thrown in summary.Throws)
        {
            if (thrown.Exception is { } exception && IsOutcome(exception, argumentException))
            {
                return $"throws '{exception.Name}'{thrown.Helper}";
            }
        }

        // Acts.ActReturnsWhatItChanged: a write that nothing returns is DD0024's finding.
        if (ActResults.Nothing(method) is not null)
        {
            // Acts.OutsideWritesAreWrites: DD0024 asks nothing of a write outside the process, so an
            // act whose only write it is and that returns nothing is this rule's to report.
            return summary.Outside is { } only && summary.Own is null && summary.Parameters.Count == 0
                ? $"{only.Verb}{only.Helper}"
                : null;
        }

        if (summary.Own is { } own)
        {
            return $"{own.Verb} on its own instance{own.Helper}";
        }

        foreach (IParameterSymbol parameter in method.Parameters)
        {
            if (summary.Parameters.TryGetValue(parameter.Ordinal, out ActBodies.Found written))
            {
                return $"{written.Verb} through its parameter '{parameter.Name}'{written.Helper}";
            }
        }

        // A call to a member the consumer named as writing (ArchWritingMembers).
        if (summary.Named is { } named)
        {
            return $"{named.Verb}{named.Helper}";
        }

        // Acts.OutsideWritesAreWrites: a file written or a request sent can fail like any write.
        if (summary.Outside is { } outside)
        {
            return $"{outside.Verb}{outside.Helper}";
        }

        return null;
    }

    /// <summary>
    /// True when throwing <paramref name="exception"/> is a way the act ends.
    /// </summary>
    /// <remarks>
    /// An <c>ArgumentException</c> says the caller broke the method's contract. That is a defect in
    /// the caller, found by a test, and not something a caller handles as a refusal.
    /// </remarks>
    private static bool IsOutcome(ITypeSymbol exception, INamedTypeSymbol? argumentException)
    {
        for (ITypeSymbol? current = exception; current is not null; current = current.BaseType)
        {
            if (argumentException is not null && SymbolEqualityComparer.Default.Equals(current, argumentException))
            {
                return false;
            }
        }

        string name = exception.ToDisplayString();

        foreach (string candidate in NotOutcomes)
        {
            if (string.Equals(name, candidate, System.StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
