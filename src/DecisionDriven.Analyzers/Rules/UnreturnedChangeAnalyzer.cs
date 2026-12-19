using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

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
/// A private method is not an act; what it writes is read as its caller's, followed through calls
/// on <c>this</c> and through a parameter passed straight on. A write to a local, or to a value the
/// method created, is how the returned value is built and is not reported.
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
            ActNamespaces acts = ActNamespaces.Read(start.Compilation);

            // Acts.ActsAreDeclared: an assembly that declared no acts has none.
            if (acts.None)
            {
                return;
            }

            start.RegisterSymbolStartAction(symbol => AnalyzeType(symbol, acts), SymbolKind.NamedType);
        });
    }

    private static void AnalyzeType(SymbolStartAnalysisContext context, ActNamespaces acts)
    {
        INamedTypeSymbol type = (INamedTypeSymbol)context.Symbol;

        if (!acts.Holds(type) || Markers.Has(type, Markers.DesignDecision))
        {
            return;
        }

        ConcurrentDictionary<IMethodSymbol, MethodFacts> facts =
            new ConcurrentDictionary<IMethodSymbol, MethodFacts>(SymbolEqualityComparer.Default);

        context.RegisterOperationBlockAction(block =>
        {
            if (block.OwningSymbol is not IMethodSymbol { MethodKind: MethodKind.Ordinary } method
                || !SymbolEqualityComparer.Default.Equals(method.ContainingType, type))
            {
                return;
            }

            MethodFacts found = new MethodFacts();

            foreach (IOperation root in block.OperationBlocks)
            {
                foreach (IOperation operation in root.DescendantsAndSelf())
                {
                    block.CancellationToken.ThrowIfCancellationRequested();

                    if (ActWrites.Classify(operation) is { } write)
                    {
                        // A lambda's parameter is the lambda's, not the act's: what is written
                        // through it is whatever the lambda was handed.
                        if (write.Root == ActWrites.Root.OwnState
                            || SymbolEqualityComparer.Default.Equals(write.Parameter?.ContainingSymbol, method))
                        {
                            found.Writes.Add(write);
                        }
                    }

                    if (operation is IInvocationOperation { TargetMethod: { MethodKind: MethodKind.Ordinary, DeclaredAccessibility: Accessibility.Private } called } invocation
                        && SymbolEqualityComparer.Default.Equals(called.ContainingType, type))
                    {
                        found.Calls.Add(Call.From(invocation, called, method));
                    }
                }
            }

            facts[method.OriginalDefinition] = found;
        });

        context.RegisterSymbolEndAction(end =>
        {
            foreach (ISymbol member in type.GetMembers())
            {
                end.CancellationToken.ThrowIfCancellationRequested();

                if (member is IMethodSymbol method && acts.IsAct(method) && !Markers.Has(method, Markers.DesignDecision))
                {
                    Report(end, type, method, facts);
                }
            }
        });
    }

    private static void Report(
        SymbolAnalysisContext context,
        INamedTypeSymbol type,
        IMethodSymbol method,
        ConcurrentDictionary<IMethodSymbol, MethodFacts> facts)
    {
        string where = $"'{type.ToDisplayString(Display.Format)}.{method.Name}'";

        foreach (IParameterSymbol parameter in method.Parameters)
        {
            if (parameter.RefKind is RefKind.Out or RefKind.Ref && parameter.Locations.Length > 0)
            {
                string kind = parameter.RefKind == RefKind.Out ? "out" : "ref";

                context.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.UnreturnedChange,
                    parameter.Locations[0],
                    $"{where} hands a change back through its {kind} parameter '{parameter.Name}'",
                    ReturnIt));
            }
        }

        Dictionary<IMethodSymbol, Summary> summaries = new Dictionary<IMethodSymbol, Summary>(SymbolEqualityComparer.Default);
        Summary summary = Summarise(method.OriginalDefinition, facts, summaries);

        foreach (IParameterSymbol parameter in method.Parameters)
        {
            // An out or ref parameter has been reported already, for what it is.
            if (parameter.RefKind is RefKind.Out or RefKind.Ref
                || !summary.Parameters.TryGetValue(parameter.Ordinal, out Found written))
            {
                continue;
            }

            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.UnreturnedChange,
                written.Location,
                $"{where} {written.Verb} through its parameter '{parameter.Name}'{written.Helper}",
                "return the changed value in the result the act returns, and leave the argument as it was given"));
        }

        if (summary.Own is { } own && ReturnsNothing(method) is { } returned && !IsDispose(method, type))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.UnreturnedChange,
                own.Location,
                $"{where} {own.Verb} on its own instance{own.Helper} and returns {returned}",
                ReturnIt));
        }
    }

    /// <summary>
    /// What <paramref name="method"/> writes, in its own body and in the private methods it calls.
    /// </summary>
    /// <remarks>
    /// A method being summarised further up the stack contributes nothing more: recursion writes
    /// what one pass through the body writes.
    /// </remarks>
    private static Summary Summarise(
        IMethodSymbol method,
        ConcurrentDictionary<IMethodSymbol, MethodFacts> facts,
        Dictionary<IMethodSymbol, Summary> summaries)
    {
        if (summaries.TryGetValue(method, out Summary? known))
        {
            return known;
        }

        Summary summary = new Summary();
        summaries[method] = summary;

        if (!facts.TryGetValue(method, out MethodFacts? found))
        {
            return summary;
        }

        foreach (ActWrites.Write write in found.Writes)
        {
            Found described = new Found(
                write.Operation.Syntax.GetLocation(),
                write.IsCall ? $"calls '{write.Member}'" : $"writes '{write.Member}'",
                string.Empty);

            if (write.Root == ActWrites.Root.OwnState)
            {
                summary.Own = Earlier(summary.Own, described);
            }
            else if (write.Parameter is { } parameter)
            {
                summary.Note(parameter.Ordinal, described);
            }
        }

        foreach (Call call in found.Calls)
        {
            Summary callee = Summarise(call.Callee, facts, summaries);
            string helper = $", in '{call.Callee.Name}'";

            if (call.OnThis && callee.Own is { } own)
            {
                summary.Own = Earlier(summary.Own, new Found(call.Location, own.Verb, helper));
            }

            foreach ((int calleeOrdinal, int callerOrdinal) in call.Passed)
            {
                if (callee.Parameters.TryGetValue(calleeOrdinal, out Found written))
                {
                    summary.Note(callerOrdinal, new Found(call.Location, written.Verb, helper));
                }
            }
        }

        return summary;
    }

    private static Found Earlier(Found? current, Found candidate) =>
        current is { } existing && existing.Location.SourceSpan.Start <= candidate.Location.SourceSpan.Start
            ? existing
            : candidate;

    /// <summary>What a method returns when it returns no value, or null when it returns one.</summary>
    private static string? ReturnsNothing(IMethodSymbol method)
    {
        if (method.ReturnsVoid)
        {
            return "void";
        }

        return method.ReturnType is INamedTypeSymbol { Arity: 0, Name: "Task" or "ValueTask" } task
            && task.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks"
            ? task.Name
            : null;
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

    /// <summary>One write as a finding will describe it.</summary>
    private readonly struct Found
    {
        internal Found(Location location, string verb, string helper)
        {
            Location = location;
            Verb = verb;
            Helper = helper;
        }

        internal Location Location { get; }

        /// <summary>"writes 'Total'" or "calls 'Lines.Add'".</summary>
        internal string Verb { get; }

        /// <summary>", in 'Apply'" when a private method made the write, or empty.</summary>
        internal string Helper { get; }
    }

    /// <summary>What one method's body does, before the calls it makes are followed.</summary>
    private sealed class MethodFacts
    {
        internal List<ActWrites.Write> Writes { get; } = new List<ActWrites.Write>();

        internal List<Call> Calls { get; } = new List<Call>();
    }

    /// <summary>What a method writes once its private callees are counted.</summary>
    private sealed class Summary
    {
        internal Found? Own { get; set; }

        /// <summary>By parameter ordinal: the first write through that parameter.</summary>
        internal Dictionary<int, Found> Parameters { get; } = new Dictionary<int, Found>();

        internal void Note(int ordinal, Found found) =>
            Parameters[ordinal] = Parameters.TryGetValue(ordinal, out Found existing) ? Earlier(existing, found) : found;
    }

    /// <summary>A call to a private method of the same type.</summary>
    private sealed class Call
    {
        private Call(IMethodSymbol callee, bool onThis, Location location, List<(int Callee, int Caller)> passed)
        {
            Callee = callee;
            OnThis = onThis;
            Location = location;
            Passed = passed;
        }

        internal IMethodSymbol Callee { get; }

        /// <summary>True when the callee runs on the caller's own instance.</summary>
        internal bool OnThis { get; }

        internal Location Location { get; }

        /// <summary>The caller's parameters passed straight on, as (callee ordinal, caller ordinal).</summary>
        internal List<(int Callee, int Caller)> Passed { get; }

        internal static Call From(IInvocationOperation invocation, IMethodSymbol called, IMethodSymbol caller)
        {
            List<(int, int)> passed = new List<(int, int)>();

            foreach (IArgumentOperation argument in invocation.Arguments)
            {
                IOperation value = argument.Value;
                while (value is IConversionOperation { IsImplicit: true } conversion)
                {
                    value = conversion.Operand;
                }

                if (argument.Parameter is { } target
                    && value is IParameterReferenceOperation { Parameter: { } source }
                    && SymbolEqualityComparer.Default.Equals(source.ContainingSymbol, caller))
                {
                    passed.Add((target.Ordinal, source.Ordinal));
                }
            }

            bool onThis = invocation.Instance is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance };

            return new Call(called.OriginalDefinition, onThis, invocation.Syntax.GetLocation(), passed);
        }
    }
}
