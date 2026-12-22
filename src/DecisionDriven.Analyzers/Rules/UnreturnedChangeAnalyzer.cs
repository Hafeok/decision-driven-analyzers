using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DecisionDriven.Analyzers.Rules;

/// <summary>
/// DD0024: what an act changed is in what it returns.
/// </summary>
/// <remarks>
/// <para>
/// <c>Acts.ActReturnsWhatItChanged</c>, tier 1. Three shapes, one finding: an <c>out</c> or
/// <c>ref</c> parameter, a write through a parameter, and a write to the act's own instance from a
/// method that returns <c>void</c>, <c>Task</c> or <c>ValueTask</c>. In each the caller, and every
/// act after it, depends on a change no signature mentions.
/// </para>
/// <para>
/// A private method is not an act; what it writes is read as its caller's (<see cref="ActBodies"/>).
/// A write to a local, or to a value the method created, is how the returned value is built and is
/// not reported.
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UnreturnedChangeAnalyzer : DiagnosticAnalyzer
{
    private const string ReturnIt = "return what it changed, in the result the act returns";

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.UnreturnedChange);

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

        context.RegisterSymbolEndAction(end => Examine(type, acts, bodies, end.CancellationToken).Report(end, Descriptors.UnreturnedChange));
    }

    /// <summary>What the rule makes of a type's acts (<c>MeasuredRules.RulesReportTheActFacts</c>).</summary>
    internal static ActCount Examine(INamedTypeSymbol type, ActNamespaces acts, ActBodies bodies, System.Threading.CancellationToken cancellation)
    {
        ActCount count = new ActCount();

        foreach (ISymbol member in type.GetMembers())
        {
            cancellation.ThrowIfCancellationRequested();

            if (member is IMethodSymbol method && acts.IsAct(method) && !Markers.Has(method, Markers.DesignDecision))
            {
                Report(count, type, method, bodies);
            }
        }

        return count;
    }

    private static void Report(
        ActCount context,
        INamedTypeSymbol type,
        IMethodSymbol method,
        ActBodies bodies)
    {
        string where = $"'{type.ToDisplayString(Display.Format)}.{method.Name}'";

        // Acts.ActReturnsWhatItChanged: bool TryRead(..., out T value) returns found-or-not and the
        // value together. The out parameter is half of what it returns, not a change handed back.
        bool tryPattern = method.ReturnType.SpecialType == SpecialType.System_Boolean
            && method.Parameters.All(parameter => parameter.RefKind != RefKind.Ref);

        bool byReference = false;

        foreach (IParameterSymbol parameter in method.Parameters)
        {
            if (tryPattern)
            {
                break;
            }

            if (parameter.RefKind is RefKind.Out or RefKind.Ref && parameter.Locations.Length > 0)
            {
                string kind = parameter.RefKind == RefKind.Out ? "out" : "ref";
                byReference = true;

                context.Add(
                    method,
                    parameter.Locations[0],
                    $"{where} hands a change back through its {kind} parameter '{parameter.Name}'",
                    ReturnIt);
            }
        }

        ActBodies.Summary summary = bodies.Summarise(method);

        // The question is asked of an act that changes something or hands a change back by reference.
        if (byReference || ActCount.Writes(summary))
        {
            context.Opportunities++;
        }

        foreach (IParameterSymbol parameter in method.Parameters)
        {
            // An out or ref parameter has been reported already, for what it is.
            if (parameter.RefKind is RefKind.Out or RefKind.Ref
                || !summary.Parameters.TryGetValue(parameter.Ordinal, out ActBodies.Found written))
            {
                continue;
            }

            context.Add(
                method,
                written.Location,
                $"{where} {written.Verb} through its parameter '{parameter.Name}'{written.Helper}",
                "return the changed value in the result the act returns, and leave the argument as it was given");
        }

        if (summary.Own is { } own && ActResults.Nothing(method) is { } returned && !IsDispose(method, type))
        {
            context.Add(
                method,
                own.Location,
                $"{where} {own.Verb} on its own instance{own.Helper} and returns {returned}",
                ReturnIt);
        }
    }

    /// <summary>
    /// <c>Dispose</c> or <c>DisposeAsync</c> on a disposable type, in any of the pattern's shapes.
    /// </summary>
    /// <remarks>
    /// The framework fixes both signatures, and releasing what the instance holds is the one change
    /// to its own state whose caller already knows what happened: the instance is finished.
    /// </remarks>
    private static bool IsDispose(IMethodSymbol method, INamedTypeSymbol type)
    {
        if (method.Name is not ("Dispose" or "DisposeAsync"))
        {
            return false;
        }

        foreach (INamedTypeSymbol implemented in type.AllInterfaces)
        {
            if (implemented.SpecialType == SpecialType.System_IDisposable
                || (implemented.Name == "IAsyncDisposable" && implemented.ContainingNamespace?.ToDisplayString() == "System"))
            {
                return true;
            }
        }

        return false;
    }
}
