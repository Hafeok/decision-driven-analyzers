using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DecisionDriven.Analyzers.Rules;

/// <summary>
/// DD0027: a cross-cutting concern is not carried inside an act that writes a thing.
/// </summary>
/// <remarks>
/// <para>
/// <c>Acts.ConcernsStayOutOfDomainActs</c>, tier 2. The concerns are two categories: observability,
/// and tolerance for success against a data store or an integration. Each belongs in a type that
/// wraps the act and takes the act's own interface, so the act does one thing and the concern is
/// written once.
/// </para>
/// <para>
/// Validation and authorisation are not concerns (<c>Acts.ValidationIsTheActsRefusal</c>): they
/// read, and they decide whether the act refuses. Catching a failure and returning it as the act's
/// outcome is not a concern either; that is what DD0025 asks for.
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class InlineConcernAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.InlineConcern);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);

        context.RegisterCompilationStartAction(start =>
        {
            ActNamespaces acts = ActNamespaces.Read(start.Compilation, start.Options, start.CancellationToken);

            // Acts.ActsAreDeclared: an assembly that declared no acts has none.
            if (acts.None)
            {
                return;
            }

            ActSettings settings = ActSettings.Read(start.Options.AnalyzerConfigOptionsProvider.GlobalOptions);

            start.RegisterSymbolStartAction(symbol => AnalyzeType(symbol, acts, settings), SymbolKind.NamedType);
        });
    }

    private static void AnalyzeType(SymbolStartAnalysisContext context, ActNamespaces acts, ActSettings settings)
    {
        INamedTypeSymbol type = (INamedTypeSymbol)context.Symbol;

        if (!acts.Holds(type) || Markers.Has(type, Markers.DesignDecision))
        {
            return;
        }

        ActBodies bodies = ActBodies.Collect(context, type, settings);

        context.RegisterSymbolEndAction(end => Examine(type, acts, bodies, end.CancellationToken).Report(end, Descriptors.InlineConcern));
    }

    /// <summary>What the rule makes of a type's acts (<c>MeasuredRules.RulesReportTheActFacts</c>).</summary>
    internal static ActCount Examine(INamedTypeSymbol type, ActNamespaces acts, ActBodies bodies, System.Threading.CancellationToken cancellation)
    {
        ActCount count = new ActCount();
        INamedTypeSymbol? wrapped = Wrapped(type);

        foreach (ISymbol member in type.GetMembers())
        {
            cancellation.ThrowIfCancellationRequested();

            if (member is not IMethodSymbol method || !acts.IsAct(method) || Markers.Has(method, Markers.DesignDecision))
            {
                continue;
            }

            ActBodies.Summary summary = bodies.Summarise(method);
            string where = $"'{type.ToDisplayString(Display.Format)}.{method.Name}'";

            if (wrapped is not null)
            {
                ReportConcernThatWrites(count, method, summary, where, wrapped);
            }
            else
            {
                ReportActThatCarries(count, method, summary, where);
            }
        }

        return count;
    }

    /// <summary>An act that writes a thing, and carries a concern beside the write.</summary>
    private static void ReportActThatCarries(ActCount context, IMethodSymbol method, ActBodies.Summary summary, string where)
    {
        ActBodies.Thing? written = First(summary.Things, own: true);

        if (written is null && summary.Outside is null)
        {
            // A read that logs is not a domain act carrying a concern; there is no write to protect.
            return;
        }

        // Acts.OutsideWritesAreWrites: with no thing written, what the act does is its write
        // outside the process, and the finding says that in place of a type.
        string does = written is { } changed
            ? $"writes '{changed.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}'"
            : summary.Outside!.Value.Verb;

        // The question is asked of an act that writes.
        context.Opportunities++;

        foreach (bool tolerance in new[] { false, true })
        {
            ActBodies.Found? first = null;

            foreach (ActBodies.Concern concern in summary.Concerns)
            {
                if (concern.IsTolerance == tolerance
                    && (first is not { } earliest || concern.Site.Location.SourceSpan.Start < earliest.Location.SourceSpan.Start))
                {
                    first = concern.Site;
                }
            }

            if (first is { } site)
            {
                string category = tolerance ? "tolerance for success" : "observability";

                context.Add(
                    method,
                    site.Location,
                    $"{where} {does} and carries {category} inline: it {site.Verb}{site.Helper}",
                    "move it to a type that wraps this act and takes the act's own interface, so the act does one thing");
            }
        }
    }

    /// <summary>A concern type whose act writes something that is not its own.</summary>
    private static void ReportConcernThatWrites(
        ActCount context,
        IMethodSymbol method,
        ActBodies.Summary summary,
        string where,
        INamedTypeSymbol wrapped)
    {
        // A concern around an act is asked whether it writes at all.
        context.Opportunities++;

        if (First(summary.Things, own: false) is { } written)
        {
            context.Add(
                method,
                written.Written.Location,
                $"{where} is a concern around '{wrapped.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}' and "
                    + $"writes '{written.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}'",
                "leave the write to the act it wraps, or make this an act of its own");
        }
    }

    /// <summary>
    /// The first thing written, by position. With <paramref name="own"/> false, writes to the
    /// method's own instance are left out: a concern may keep its own counters.
    /// </summary>
    private static ActBodies.Thing? First(List<ActBodies.Thing> things, bool own)
    {
        ActBodies.Thing? first = null;

        foreach (ActBodies.Thing thing in things)
        {
            if ((own || thing.Root != ActWrites.Root.OwnState)
                && (first is not { } earliest || thing.Written.Location.SourceSpan.Start < earliest.Written.Location.SourceSpan.Start))
            {
                first = thing;
            }
        }

        return first;
    }

    /// <summary>
    /// The interface <paramref name="type"/> wraps, or null when it wraps none.
    /// </summary>
    /// <remarks>
    /// A type that implements an interface and takes that same interface in its constructor is a
    /// decorator. That shape is how a concern is put around an act without the act knowing.
    /// </remarks>
    private static INamedTypeSymbol? Wrapped(INamedTypeSymbol type)
    {
        foreach (IMethodSymbol constructor in type.InstanceConstructors)
        {
            foreach (IParameterSymbol parameter in constructor.Parameters)
            {
                if (parameter.Type is INamedTypeSymbol { TypeKind: TypeKind.Interface } taken)
                {
                    foreach (INamedTypeSymbol implemented in type.AllInterfaces)
                    {
                        if (SymbolEqualityComparer.Default.Equals(implemented, taken))
                        {
                            return taken;
                        }
                    }
                }
            }
        }

        return null;
    }
}
