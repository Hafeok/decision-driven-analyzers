using System.Collections.Concurrent;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace DecisionDriven.Analyzers.Rules;

/// <summary>
/// What the methods of one type write and throw, with their private methods followed.
/// </summary>
/// <remarks>
/// <para>
/// <c>Acts.WritesAreClassifiedOnce</c>: the act rules ask different questions of the same reading,
/// so the reading is made here once per type and each rule summarises from it.
/// </para>
/// <para>
/// A private method is not an act (<c>Acts.ActsAreDeclared</c>). What it writes or throws is its
/// caller's, followed through calls on <c>this</c> and through a parameter passed straight on, to
/// any depth. A method being summarised further up the stack contributes nothing more: recursion
/// does what one pass through the body does.
/// </para>
/// </remarks>
internal sealed class ActBodies
{
    private readonly INamedTypeSymbol type;

    private readonly ConcurrentDictionary<IMethodSymbol, MethodFacts> facts =
        new ConcurrentDictionary<IMethodSymbol, MethodFacts>(SymbolEqualityComparer.Default);

    private ActBodies(INamedTypeSymbol type)
    {
        this.type = type;
    }

    /// <summary>
    /// Starts reading the bodies of <paramref name="type"/>'s methods. Summaries are complete once
    /// the symbol-end action runs.
    /// </summary>
    internal static ActBodies Collect(SymbolStartAnalysisContext context, INamedTypeSymbol type)
    {
        ActBodies bodies = new ActBodies(type);
        context.RegisterOperationBlockAction(bodies.Read);
        return bodies;
    }

    /// <summary>What <paramref name="method"/> does, with the private methods it calls counted.</summary>
    internal Summary Summarise(IMethodSymbol method) =>
        Summarise(method.OriginalDefinition, new Dictionary<IMethodSymbol, Summary>(SymbolEqualityComparer.Default));

    private void Read(OperationBlockAnalysisContext block)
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
                    // A lambda's parameter is the lambda's, not the method's: what is written
                    // through it is whatever the lambda was handed.
                    if (write.Root == ActWrites.Root.OwnState
                        || SymbolEqualityComparer.Default.Equals(write.Parameter?.ContainingSymbol, method))
                    {
                        found.Writes.Add(write);
                    }
                }

                if (operation is IThrowOperation thrown)
                {
                    found.Throws.Add(thrown);
                }

                if (operation is IInvocationOperation { TargetMethod: { MethodKind: MethodKind.Ordinary, DeclaredAccessibility: Accessibility.Private } called } invocation
                    && SymbolEqualityComparer.Default.Equals(called.ContainingType, type))
                {
                    found.Calls.Add(Call.From(invocation, called, method));
                }
            }
        }

        facts[method.OriginalDefinition] = found;
    }

    private Summary Summarise(IMethodSymbol method, Dictionary<IMethodSymbol, Summary> summaries)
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

        foreach (IThrowOperation thrown in found.Throws)
        {
            summary.Throws.Add(new Thrown(ThrownType(thrown), thrown.Syntax.GetLocation(), string.Empty));
        }

        foreach (Call call in found.Calls)
        {
            Summary callee = Summarise(call.Callee, summaries);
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

            // A copy: a method that calls itself is its own callee, and is being added to.
            foreach (Thrown thrown in callee.Throws.ToArray())
            {
                summary.Throws.Add(new Thrown(thrown.Exception, call.Location, helper));
            }
        }

        return summary;
    }

    /// <summary>
    /// The type a throw names, or null for a rethrow. The compiler converts the operand to
    /// <c>System.Exception</c>, and that conversion is not what was written.
    /// </summary>
    private static ITypeSymbol? ThrownType(IThrowOperation thrown)
    {
        IOperation? operand = thrown.Exception;

        while (operand is IConversionOperation { IsImplicit: true } conversion)
        {
            operand = conversion.Operand;
        }

        return operand?.Type;
    }

    private static Found Earlier(Found? current, Found candidate) =>
        current is { } existing && existing.Location.SourceSpan.Start <= candidate.Location.SourceSpan.Start
            ? existing
            : candidate;

    /// <summary>One write as a finding will describe it.</summary>
    internal readonly struct Found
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

    /// <summary>One throw.</summary>
    internal readonly struct Thrown
    {
        internal Thrown(ITypeSymbol? exception, Location location, string helper)
        {
            Exception = exception;
            Location = location;
            Helper = helper;
        }

        /// <summary>The exception type thrown, or null for a rethrow.</summary>
        internal ITypeSymbol? Exception { get; }

        internal Location Location { get; }

        /// <summary>", in 'Apply'" when a private method threw, or empty.</summary>
        internal string Helper { get; }
    }

    /// <summary>What a method writes and throws once its private callees are counted.</summary>
    internal sealed class Summary
    {
        /// <summary>The first write to the method's own instance, or null.</summary>
        internal Found? Own { get; set; }

        /// <summary>By parameter ordinal: the first write through that parameter.</summary>
        internal Dictionary<int, Found> Parameters { get; } = new Dictionary<int, Found>();

        internal List<Thrown> Throws { get; } = new List<Thrown>();

        internal void Note(int ordinal, Found found) =>
            Parameters[ordinal] = Parameters.TryGetValue(ordinal, out Found existing) ? Earlier(existing, found) : found;
    }

    /// <summary>What one method's body does, before the calls it makes are followed.</summary>
    private sealed class MethodFacts
    {
        internal List<ActWrites.Write> Writes { get; } = new List<ActWrites.Write>();

        internal List<IThrowOperation> Throws { get; } = new List<IThrowOperation>();

        internal List<Call> Calls { get; } = new List<Call>();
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
