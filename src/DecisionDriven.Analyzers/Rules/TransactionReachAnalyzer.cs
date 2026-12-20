using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DecisionDriven.Analyzers.Rules;

/// <summary>
/// DD0028: a transaction reaches one store.
/// </summary>
/// <remarks>
/// <para>
/// <c>Acts.TransactionReachesOneStore</c>, tier 2. A transaction is a solution to the tolerance
/// problem: everything inside it succeeds, or all of it is reverted. It can revert only what its
/// own store can roll back, so a write to anything else inside it is one the scope promises to
/// revert and cannot.
/// </para>
/// <para>
/// The answers are an outbox, where the message is a row in the same transaction and is sent
/// afterwards, and a compensating act, which is a new act with its own result and not a revert.
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TransactionReachAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.TransactionReach);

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
            Compilation compilation = start.Compilation;

            start.RegisterSymbolStartAction(symbol => AnalyzeType(symbol, acts, settings, compilation), SymbolKind.NamedType);
        });
    }

    private static void AnalyzeType(SymbolStartAnalysisContext context, ActNamespaces acts, ActSettings settings, Compilation compilation)
    {
        INamedTypeSymbol type = (INamedTypeSymbol)context.Symbol;

        if (!acts.Holds(type) || Markers.Has(type, Markers.DesignDecision))
        {
            return;
        }

        ActBodies bodies = ActBodies.Collect(context, type, settings);

        context.RegisterSymbolEndAction(end =>
        {
            foreach (ISymbol member in type.GetMembers())
            {
                end.CancellationToken.ThrowIfCancellationRequested();

                if (member is IMethodSymbol method && acts.IsAct(method) && !Markers.Has(method, Markers.DesignDecision))
                {
                    Report(end, compilation, $"'{type.ToDisplayString(Display.Format)}.{method.Name}'", bodies.Summarise(method));
                }
            }
        });
    }

    private static void Report(SymbolAnalysisContext context, Compilation compilation, string where, ActBodies.Summary summary)
    {
        List<ActBodies.Thing> ordered = new List<ActBodies.Thing>();

        foreach (ActBodies.Thing thing in summary.Things)
        {
            // Only a named writing member is a write to a store. A field set inside the scope is
            // the method's own memory, which no transaction was ever going to revert.
            if (thing.Scope is not null && thing.Store is not null && thing.Root == ActWrites.Root.Named)
            {
                ordered.Add(thing);
            }
        }

        ordered.Sort((left, right) => left.Written.Location.SourceSpan.Start.CompareTo(right.Written.Location.SourceSpan.Start));

        // An ambient transaction has no store of its own: its store is the first one written in it.
        Dictionary<ActBodies.Scope, ITypeSymbol> stores = new Dictionary<ActBodies.Scope, ITypeSymbol>();

        foreach (ActBodies.Thing thing in ordered)
        {
            ActBodies.Scope scope = thing.Scope!;

            if (!stores.TryGetValue(scope, out ITypeSymbol? store))
            {
                stores[scope] = store = scope.Store ?? thing.Store!;
            }

            if (Same(compilation, store, thing.Store!))
            {
                continue;
            }

            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.TransactionReach,
                thing.Written.Location,
                $"{where} {thing.Written.Verb}{thing.Written.Helper} on '{Name(thing.Store!)}' inside a transaction on '{Name(store)}', "
                    + "which cannot revert it",
                "write an outbox row in the same transaction and send it afterwards, or make it a compensating act of its own"));
        }
    }

    /// <summary>
    /// True when two receivers are the same store as far as their types say: the same type, or one
    /// a base or an interface of the other.
    /// </summary>
    private static bool Same(Compilation compilation, ITypeSymbol left, ITypeSymbol right) =>
        SymbolEqualityComparer.Default.Equals(left, right)
        || compilation.ClassifyCommonConversion(left, right) is { IsImplicit: true, IsReference: true } or { IsIdentity: true }
        || compilation.ClassifyCommonConversion(right, left) is { IsImplicit: true, IsReference: true };

    private static string Name(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
}
