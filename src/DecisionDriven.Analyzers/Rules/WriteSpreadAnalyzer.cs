using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DecisionDriven.Analyzers.Rules;

/// <summary>
/// DD0026: an act writes one thing.
/// </summary>
/// <remarks>
/// <para>
/// <c>Acts.ActWritesOneThing</c>, tier 2. A thing is the type of the value whose field or property
/// is written, or of the first argument to a member the consumer named in
/// <c>ArchWritingMembers</c>. An act that writes two is reported at the first write of the second
/// one; a type whose acts each write one thing, and not the same one, is reported once on the type.
/// </para>
/// <para>
/// A transaction is the scope: what is written inside one succeeds or is reverted together, so it
/// counts as one thing however many types it touches. Whether everything inside it can in fact be
/// reverted is DD0028's question.
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WriteSpreadAnalyzer : DiagnosticAnalyzer
{
    private const string OneTransaction = "one transaction";

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.WriteSpread);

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

        context.RegisterSymbolEndAction(end => Examine(type, acts, bodies, end.CancellationToken).Report(end, Descriptors.WriteSpread));
    }

    /// <summary>What the rule makes of a type's acts (<c>MeasuredRules.RulesReportTheActFacts</c>).</summary>
    internal static ActCount Examine(INamedTypeSymbol type, ActNamespaces acts, ActBodies bodies, System.Threading.CancellationToken cancellation)
    {
        ActCount count = new ActCount();
        bool reported = false;

        // Across the type's acts: each thing, with the first act that writes it.
        List<(string Thing, string Act)> across = new List<(string, string)>();

        foreach (ISymbol member in type.GetMembers())
        {
            cancellation.ThrowIfCancellationRequested();

            if (member is not IMethodSymbol method || !acts.IsAct(method) || Markers.Has(method, Markers.DesignDecision))
            {
                continue;
            }

            ActBodies.Summary summary = bodies.Summarise(method);
            List<string> things = Things(summary, out Location? second);

            if (ActCount.Writes(summary))
            {
                count.Opportunities++;
            }

            if (second is not null)
            {
                reported = true;

                count.Add(
                    method,
                    second,
                    $"'{type.ToDisplayString(Display.Format)}.{method.Name}' writes {Listed(things)}",
                    "give each thing its own act, or write them inside one transaction on one store");
            }

            foreach (string thing in things)
            {
                if (thing != OneTransaction && !across.Exists(entry => entry.Thing == thing))
                {
                    across.Add((thing, method.Name));
                }
            }
        }

        // One fault is said once: a type with an act already reported is not reported again.
        if (!reported && across.Count > 1 && type.Locations.Length > 0)
        {
            List<string> named = new List<string>();

            foreach ((string thing, string act) in across)
            {
                named.Add($"{thing} in '{act}'");
            }

            count.Add(
                type,
                type.Locations[0],
                $"'{type.ToDisplayString(Display.Format)}' has acts that write {Listed(named)}",
                "give each thing its own type, so that one type changes for one thing");
        }

        return count;
    }

    /// <summary>
    /// The distinct things <paramref name="summary"/> writes, in the order they are first written.
    /// </summary>
    /// <param name="summary">The act, with its private methods followed.</param>
    /// <param name="second">Where the second distinct thing is first written, or null.</param>
    private static List<string> Things(ActBodies.Summary summary, out Location? second)
    {
        List<ActBodies.Thing> ordered = new List<ActBodies.Thing>(summary.Things);
        ordered.Sort((left, right) => left.Written.Location.SourceSpan.Start.CompareTo(right.Written.Location.SourceSpan.Start));

        // A transaction that writes several types is itself the one thing written. One that writes
        // a single type is that type, so the same type written outside it is not a second thing.
        Dictionary<ActBodies.Scope, HashSet<ITypeSymbol>> within = new Dictionary<ActBodies.Scope, HashSet<ITypeSymbol>>();

        foreach (ActBodies.Thing thing in ordered)
        {
            if (thing.Scope is { } scope)
            {
                if (!within.TryGetValue(scope, out HashSet<ITypeSymbol>? types))
                {
                    within[scope] = types = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
                }

                types.Add(thing.Type.OriginalDefinition);
            }
        }

        HashSet<ITypeSymbol> seenTypes = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        HashSet<ActBodies.Scope> seenScopes = new HashSet<ActBodies.Scope>();
        List<string> names = new List<string>();
        second = null;

        foreach (ActBodies.Thing thing in ordered)
        {
            bool added;
            string name;

            if (thing.Scope is { } scope && within[scope].Count > 1)
            {
                added = seenScopes.Add(scope);
                name = OneTransaction;
            }
            else
            {
                added = seenTypes.Add(thing.Type.OriginalDefinition);
                name = $"'{thing.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}'";
            }

            if (added)
            {
                names.Add(name);

                if (names.Count == 2)
                {
                    second = thing.Written.Location;
                }
            }
        }

        return names;
    }

    /// <summary>"a and b", or "a, b and c".</summary>
    private static string Listed(List<string> names) =>
        names.Count <= 1
            ? string.Concat(names)
            : string.Join(", ", names.GetRange(0, names.Count - 1)) + " and " + names[names.Count - 1];
}
