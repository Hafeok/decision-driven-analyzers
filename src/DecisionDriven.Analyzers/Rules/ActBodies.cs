using System.Collections.Concurrent;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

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

    private readonly ActSettings settings;

    private ActBodies(INamedTypeSymbol type, ActSettings settings)
    {
        this.type = type;
        this.settings = settings;
    }

    /// <summary>
    /// Starts reading the bodies of <paramref name="type"/>'s methods. Summaries are complete once
    /// the symbol-end action runs.
    /// </summary>
    internal static ActBodies Collect(SymbolStartAnalysisContext context, INamedTypeSymbol type, ActSettings settings)
    {
        ActBodies bodies = new ActBodies(type, settings);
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
        List<IOperation> starts = new List<IOperation>();
        List<IInvocationOperation> commits = new List<IInvocationOperation>();

        foreach (IOperation root in block.OperationBlocks)
        {
            foreach (IOperation operation in root.DescendantsAndSelf())
            {
                block.CancellationToken.ThrowIfCancellationRequested();

                if (ActWrites.Classify(operation, settings.Writing) is { } write)
                {
                    // A lambda's parameter is the lambda's, not the method's: what is written
                    // through it is whatever the lambda was handed.
                    if (write.Root != ActWrites.Root.Parameter
                        || SymbolEqualityComparer.Default.Equals(write.Parameter?.ContainingSymbol, method))
                    {
                        found.Writes.Add(write);
                    }
                }

                if (operation is IThrowOperation thrown)
                {
                    found.Throws.Add(thrown);
                }

                if (operation is IInvocationOperation { TargetMethod: { } target } any)
                {
                    if (Concern.From(any, target, settings) is { } concern)
                    {
                        found.Concerns.Add(concern);
                    }

                    if (settings.TransactionStarts.Names(target))
                    {
                        starts.Add(any);
                    }
                    else if (target.Name is "Commit" or "CommitAsync" or "Complete")
                    {
                        commits.Add(any);
                    }
                }
                else if (operation is IObjectCreationOperation { Constructor: { } constructor } && settings.TransactionStarts.Names(constructor))
                {
                    starts.Add(operation);
                }

                if (operation is IInvocationOperation { TargetMethod: { MethodKind: MethodKind.Ordinary, DeclaredAccessibility: Accessibility.Private } called } invocation
                    && SymbolEqualityComparer.Default.Equals(called.ContainingType, type))
                {
                    found.Calls.Add(Call.From(invocation, called, method));
                }
            }
        }

        foreach (IOperation start in starts)
        {
            if (Scope.From(start, commits) is { } scope)
            {
                found.Scopes.Add(scope);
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
            if (write.Root == ActWrites.Root.Outside)
            {
                // The member is the kind and the call, as ActWrites wrote them.
                string[] parts = write.Member.Split('|');
                summary.Outside = Earlier(
                    summary.Outside,
                    new Found(write.Operation.Syntax.GetLocation(), $"writes {parts[0]}, calling '{parts[1]}'", string.Empty));
                continue;
            }

            Found described = new Found(
                write.Operation.Syntax.GetLocation(),
                write.IsCall ? $"calls '{write.Member}'" : $"writes '{write.Member}'",
                string.Empty);

            if (write.Root == ActWrites.Root.OwnState)
            {
                summary.Own = Earlier(summary.Own, described);
            }
            else if (write.Root == ActWrites.Root.Named)
            {
                summary.Named = Earlier(summary.Named, described);
            }
            else if (write.Parameter is { } parameter)
            {
                summary.Note(parameter.Ordinal, described);
            }

            if (write.Thing is { } thing)
            {
                summary.Things.Add(new Thing(
                    thing,
                    described,
                    found.ScopeAt(described.Location),
                    write.Store,
                    write.Root,
                    write.Parameter?.Ordinal ?? -1));
            }
        }

        summary.Concerns.AddRange(found.Concerns);

        foreach (IThrowOperation thrown in found.Throws)
        {
            summary.Throws.Add(new Thrown(ThrownType(thrown), thrown.Syntax.GetLocation(), string.Empty));
        }

        // What a helper contributes is carried up once per kind, not once per path to it. Helpers
        // that call each other, each from several places, otherwise hand the same throw or the
        // same write up along every path, and the number of paths doubles with each level.
        HashSet<ITypeSymbol?> carriedThrows = new HashSet<ITypeSymbol?>(SymbolEqualityComparer.Default);
        HashSet<bool> carriedConcerns = new HashSet<bool>();
        HashSet<(ITypeSymbol? Type, ActWrites.Root Root, int Ordinal, Scope? Scope, ITypeSymbol? Store)> carriedThings =
            new HashSet<(ITypeSymbol?, ActWrites.Root, int, Scope?, ITypeSymbol?)>(CarriedThings.Instance);

        foreach (Call call in found.Calls)
        {
            Summary callee = Summarise(call.Callee, summaries);

            // A method that calls itself, or one further up that is still being summarised and
            // calls back down: what it has so far is already on its way up by another route.
            if (ReferenceEquals(callee, summary))
            {
                continue;
            }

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

            foreach (Thrown thrown in callee.Throws)
            {
                if (carriedThrows.Add(thrown.Exception))
                {
                    summary.Throws.Add(new Thrown(thrown.Exception, call.Location, helper));
                }
            }

            foreach (Concern concern in callee.Concerns)
            {
                if (carriedConcerns.Add(concern.IsTolerance))
                {
                    summary.Concerns.Add(new Concern(concern.IsTolerance, new Found(call.Location, concern.Site.Verb, helper)));
                }
            }

            if (callee.Outside is { } outside)
            {
                summary.Outside = Earlier(summary.Outside, new Found(call.Location, outside.Verb, helper));
            }

            if (callee.Named is { } named)
            {
                summary.Named = Earlier(summary.Named, new Found(call.Location, named.Verb, helper));
            }

            Scope? around = found.ScopeAt(call.Location);

            foreach (Thing thing in callee.Things)
            {
                int ordinal = -1;

                // What a private method writes is its caller's only where the caller can be said to
                // hold it: its own instance, an argument it passed straight on, or a named store.
                bool counts = thing.Root switch
                {
                    ActWrites.Root.Named => true,
                    ActWrites.Root.OwnState => call.OnThis,
                    _ => call.PassedOn(thing.Ordinal, out ordinal),
                };

                if (counts && carriedThings.Add((thing.Type, thing.Root, ordinal, thing.Scope ?? around, thing.Store)))
                {
                    summary.Things.Add(new Thing(
                        thing.Type,
                        new Found(call.Location, thing.Written.Verb, helper),
                        thing.Scope ?? around,
                        thing.Store,
                        thing.Root,
                        ordinal));
                }
            }
        }

        return summary;
    }

    /// <summary>One thing carried up from a helper: the same type, held the same way, in the same transaction.</summary>
    private sealed class CarriedThings : IEqualityComparer<(ITypeSymbol? Type, ActWrites.Root Root, int Ordinal, Scope? Scope, ITypeSymbol? Store)>
    {
        internal static readonly CarriedThings Instance = new CarriedThings();

        public bool Equals(
            (ITypeSymbol? Type, ActWrites.Root Root, int Ordinal, Scope? Scope, ITypeSymbol? Store) x,
            (ITypeSymbol? Type, ActWrites.Root Root, int Ordinal, Scope? Scope, ITypeSymbol? Store) y) =>
            SymbolEqualityComparer.Default.Equals(x.Type, y.Type)
            && x.Root == y.Root
            && x.Ordinal == y.Ordinal
            && ReferenceEquals(x.Scope, y.Scope)
            && SymbolEqualityComparer.Default.Equals(x.Store, y.Store);

        public int GetHashCode((ITypeSymbol? Type, ActWrites.Root Root, int Ordinal, Scope? Scope, ITypeSymbol? Store) obj) =>
            SymbolEqualityComparer.Default.GetHashCode(obj.Type) ^ ((int)obj.Root * 397) ^ obj.Ordinal;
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

    /// <summary>
    /// One transaction in a method body: from where it starts to its commit, or to the end of the
    /// block or the <c>using</c> statement it was started in.
    /// </summary>
    /// <remarks>
    /// <c>Acts.TransactionReachesOneStore</c>. A transaction is the scope: what is written inside it
    /// succeeds or is reverted together, which is why it counts as one thing written
    /// (<c>Acts.ActWritesOneThing</c>).
    /// </remarks>
    internal sealed class Scope
    {
        private Scope(TextSpan span, SyntaxTree tree, ITypeSymbol? store, Location start)
        {
            Span = span;
            Tree = tree;
            Store = store;
            Start = start;
        }

        internal TextSpan Span { get; }

        internal SyntaxTree Tree { get; }

        /// <summary>
        /// The type of what the transaction was started on, or null for an ambient transaction,
        /// whose store is the first one written inside it.
        /// </summary>
        internal ITypeSymbol? Store { get; }

        internal Location Start { get; }

        internal bool Contains(Location location) =>
            location.SourceTree == Tree && Span.Contains(location.SourceSpan.Start);

        internal static Scope? From(IOperation start, List<IInvocationOperation> commits)
        {
            TextSpan? span = null;

            for (IOperation? parent = start.Parent; parent is not null; parent = parent.Parent)
            {
                if (parent is IUsingOperation statement && statement.Resources.Syntax.Span.Contains(start.Syntax.Span))
                {
                    span = statement.Body.Syntax.Span;
                    break;
                }

                if (parent is IBlockOperation block)
                {
                    span = TextSpan.FromBounds(start.Syntax.Span.End, block.Syntax.Span.End);
                    break;
                }
            }

            if (span is not { } whole)
            {
                return null;
            }

            int end = -1;

            foreach (IInvocationOperation commit in commits)
            {
                if (commit.Syntax.SyntaxTree == start.Syntax.SyntaxTree && whole.Contains(commit.Syntax.Span.Start))
                {
                    end = System.Math.Max(end, commit.Syntax.Span.End);
                }
            }

            ITypeSymbol? store = start is IInvocationOperation invocation
                ? ActWrites.Held(invocation.Instance) ?? invocation.TargetMethod.ContainingType
                : null;

            return new Scope(
                end < 0 ? whole : TextSpan.FromBounds(whole.Start, end),
                start.Syntax.SyntaxTree,
                store,
                start.Syntax.GetLocation());
        }
    }

    /// <summary>
    /// One place a method carries a cross-cutting concern inline
    /// (<c>Acts.ConcernsStayOutOfDomainActs</c>).
    /// </summary>
    internal readonly struct Concern
    {
        internal Concern(bool isTolerance, Found site)
        {
            IsTolerance = isTolerance;
            Site = site;
        }

        /// <summary>True for tolerance for success; false for observability.</summary>
        internal bool IsTolerance { get; }

        /// <summary>Where, and what it does: "calls 'ILogger.LogInformation'".</summary>
        internal Found Site { get; }

        internal static Concern? From(IInvocationOperation call, IMethodSymbol target, ActSettings settings)
        {
            // logger.LogInformation(...) is an extension method: its receiver is its first argument.
            IOperation? receiver = call.Instance is null && target.IsExtensionMethod && call.Arguments.Length > 0
                ? call.Arguments[0].Value
                : call.Instance;

            while (receiver is IConversionOperation { IsImplicit: true } conversion)
            {
                receiver = conversion.Operand;
            }

            ITypeSymbol? on = receiver?.Type ?? target.ContainingType;

            if (on is null)
            {
                return null;
            }

            bool tolerance = settings.Tolerance.NamesType(on);

            if (!tolerance && !settings.Observability.NamesType(on))
            {
                // A retry: this call is a named writing member, inside a try with a catch, inside a loop.
                return settings.Writing.Names(target) && Retried(call)
                    ? new Concern(true, new Found(call.Syntax.GetLocation(), $"retries '{target.ContainingType?.Name}.{target.Name}' in a loop", string.Empty))
                    : null;
            }

            return new Concern(tolerance, new Found(call.Syntax.GetLocation(), $"calls '{on.Name}.{target.Name}'", string.Empty));
        }

        /// <summary>True when <paramref name="call"/> is in the body of a try that has a catch, and that try is in a loop.</summary>
        private static bool Retried(IOperation call)
        {
            bool caught = false;

            for (IOperation? child = call, parent = call.Parent; parent is not null; child = parent, parent = parent.Parent)
            {
                if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation)
                {
                    return false;
                }

                if (parent is ITryOperation { Catches.Length: > 0 } guarded && guarded.Body == child)
                {
                    caught = true;
                }
                else if (caught && parent is ILoopOperation)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>One thing a method writes (<c>Acts.ActWritesOneThing</c>).</summary>
    internal readonly struct Thing
    {
        internal Thing(ITypeSymbol type, Found written, Scope? scope, ITypeSymbol? store, ActWrites.Root root, int ordinal)
        {
            Type = type;
            Written = written;
            Scope = scope;
            Store = store;
            Root = root;
            Ordinal = ordinal;
        }

        /// <summary>The type of what was written.</summary>
        internal ITypeSymbol Type { get; }

        internal Found Written { get; }

        /// <summary>The transaction the write is inside, or null.</summary>
        internal Scope? Scope { get; }

        /// <summary>For a named writing member, the type of what it was called on.</summary>
        internal ITypeSymbol? Store { get; }

        internal ActWrites.Root Root { get; }

        /// <summary>The parameter written through, or -1.</summary>
        internal int Ordinal { get; }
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

        /// <summary>The first call to a member the consumer named as writing, or null.</summary>
        internal Found? Named { get; set; }

        /// <summary>The first call that changes something outside the process (<c>Acts.OutsideWritesAreWrites</c>).</summary>
        internal Found? Outside { get; set; }

        /// <summary>Every write, as the thing it writes.</summary>
        internal List<Thing> Things { get; } = new List<Thing>();

        /// <summary>Every place a cross-cutting concern is carried inline.</summary>
        internal List<Concern> Concerns { get; } = new List<Concern>();

        internal void Note(int ordinal, Found found) =>
            Parameters[ordinal] = Parameters.TryGetValue(ordinal, out Found existing) ? Earlier(existing, found) : found;
    }

    /// <summary>What one method's body does, before the calls it makes are followed.</summary>
    private sealed class MethodFacts
    {
        internal List<ActWrites.Write> Writes { get; } = new List<ActWrites.Write>();

        internal List<IThrowOperation> Throws { get; } = new List<IThrowOperation>();

        internal List<Call> Calls { get; } = new List<Call>();

        internal List<Scope> Scopes { get; } = new List<Scope>();

        internal List<Concern> Concerns { get; } = new List<Concern>();

        /// <summary>The innermost transaction around <paramref name="location"/>, or null.</summary>
        internal Scope? ScopeAt(Location location)
        {
            Scope? innermost = null;

            foreach (Scope scope in Scopes)
            {
                if (scope.Contains(location) && (innermost is null || scope.Span.Start > innermost.Span.Start))
                {
                    innermost = scope;
                }
            }

            return innermost;
        }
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

        /// <summary>True when the callee's parameter <paramref name="callee"/> was one of the caller's, passed straight on.</summary>
        internal bool PassedOn(int callee, out int caller)
        {
            foreach ((int target, int source) in Passed)
            {
                if (target == callee)
                {
                    caller = source;
                    return true;
                }
            }

            caller = -1;
            return false;
        }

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
