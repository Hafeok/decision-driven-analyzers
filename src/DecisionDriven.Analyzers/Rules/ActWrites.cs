using System;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace DecisionDriven.Analyzers.Rules;

/// <summary>
/// What an operation writes, as every rule about acts reads it.
/// </summary>
/// <remarks>
/// <para>
/// <c>Acts.WritesAreClassifiedOnce</c>. A write is an assignment, compound assignment, increment or
/// decrement whose target is instance state reached through <c>this</c> or through a parameter; the
/// same state passed by <c>ref</c> or <c>out</c>; or a call on a framework collection reached that
/// way that is not known to read it (<see cref="HeldCollectionReads"/>, and <see cref="Reads"/>).
/// </para>
/// <para>
/// A write to a local, or to a value the method created, is not one: that is how the value an act
/// returns gets built. Neither is the implicit receiver of an object initializer, for the same
/// reason.
/// </para>
/// </remarks>
internal static class ActWrites
{
    /// <summary>
    /// Members of the framework's collections that read, beyond the ones
    /// <see cref="HeldCollectionReads"/> knows.
    /// </summary>
    /// <remarks>
    /// DD0019 can afford a short list, because a model class that searches a list it holds is rare
    /// and a decision answers for it. An act searches what it was given all the time. The list is
    /// closed and by name, on a receiver already known to be a framework collection, and anything
    /// not on it is still a write.
    /// </remarks>
    private static readonly string[] Reads =
    {
        "Contains", "Exists", "Find", "FindAll", "FindIndex", "FindLast", "FindLastIndex", "LastIndexOf",
        "BinarySearch", "TrueForAll", "ConvertAll", "GetRange", "ToArray", "CopyTo", "AsReadOnly",
        "Peek", "TryPeek", "GetValueOrDefault", "IsSubsetOf", "IsSupersetOf", "IsProperSubsetOf",
        "IsProperSupersetOf", "Overlaps", "SetEquals",
    };

    /// <summary>Where a written value is reached from.</summary>
    internal enum Root
    {
        /// <summary>The instance the method was called on.</summary>
        OwnState,

        /// <summary>An argument the caller passed.</summary>
        Parameter,

        /// <summary>
        /// Whatever a member the consumer named as writing writes to: a store or an integration,
        /// wherever the method got hold of it.
        /// </summary>
        Named,

        /// <summary>A call that changes something outside the process (<see cref="OutsideWrites"/>).</summary>
        Outside,
    }

    /// <summary>One write.</summary>
    internal readonly struct Write
    {
        internal Write(
            Root root,
            IParameterSymbol? parameter,
            string member,
            bool isCall,
            IOperation operation,
            ITypeSymbol? thing,
            ITypeSymbol? store = null)
        {
            Root = root;
            Parameter = parameter;
            Member = member;
            IsCall = isCall;
            Operation = operation;
            Thing = thing;
            Store = store;
        }

        internal Root Root { get; }

        /// <summary>The parameter written through, when <see cref="Root"/> is a parameter.</summary>
        internal IParameterSymbol? Parameter { get; }

        /// <summary>What was written, as a reader of the code would name it.</summary>
        internal string Member { get; }

        /// <summary>True when the write is a call that changes a collection, not an assignment.</summary>
        internal bool IsCall { get; }

        internal IOperation Operation { get; }

        /// <summary>
        /// The thing written (<c>Acts.ActWritesOneThing</c>): the type of the value whose field or
        /// property is written, or of the first argument to a named writing member.
        /// </summary>
        internal ITypeSymbol? Thing { get; }

        /// <summary>For a named writing member, the type of what the call was made on.</summary>
        internal ITypeSymbol? Store { get; }
    }

    /// <summary>The write <paramref name="operation"/> makes, or null when it makes none.</summary>
    /// <param name="operation">The operation to read.</param>
    /// <param name="writing">The members the consumer named as writing (<c>ArchWritingMembers</c>).</param>
    internal static Write? Classify(IOperation operation, NamedMembers writing)
    {
        IOperation? target = operation switch
        {
            IAssignmentOperation assignment => assignment.Target,
            IIncrementOrDecrementOperation step => step.Target,
            IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } argument => argument.Value,
            _ => null,
        };

        if (target is not null)
        {
            return Reached(target, operation, viaMember: false);
        }

        // store.Save(order): a member the consumer said writes, on whatever it was called on.
        if (operation is IInvocationOperation { TargetMethod: { } named } call && writing.Names(named))
        {
            return NamedWrite(call, named);
        }

        // File.Delete(name): a call that changes something outside the process. It is a write and
        // not a thing: what it changed has no type here (Acts.OutsideWritesAreWrites).
        if (operation is IInvocationOperation { TargetMethod: { ContainingType: { } outsideType } outside } outsideCall
            && OutsideWrites.Kind(MetadataName(outsideType), outside.Name) is { } kind)
        {
            return new Write(Root.Outside, null, $"{kind}|{outsideType.Name}.{outside.Name}", isCall: true, outsideCall, thing: null);
        }

        // items.Add(x): a call that changes a collection, on state the method did not create.
        if (operation is IInvocationOperation { Instance: { } receiver, TargetMethod: { } called }
            && called.MethodKind != MethodKind.DelegateInvoke
            && receiver.Type is { } held
            && called.ContainingType?.SpecialType != SpecialType.System_Object
            && IsCollection(held)
            && !HeldCollectionReads.IsRead(called, held)
            && Array.IndexOf(Reads, called.Name) < 0)
        {
            return Reached(receiver, operation, viaMember: true, called.Name);
        }

        return null;
    }

    /// <summary>
    /// What <paramref name="receiver"/> is reached from: the field, property, parameter or local at
    /// the start of the chain, and its type. <c>context.Orders.Add(x)</c> is held by
    /// <c>context</c>.
    /// </summary>
    internal static ITypeSymbol? Held(IOperation? receiver)
    {
        ITypeSymbol? type = receiver?.Type;
        IOperation? current = receiver;

        while (current is not null)
        {
            switch (current)
            {
                case IConversionOperation conversion:
                    current = conversion.Operand;
                    continue;

                case IParenthesizedOperation parenthesized:
                    current = parenthesized.Operand;
                    continue;

                case IInvocationOperation { Instance: { } instance }:
                    current = instance;
                    continue;

                case IFieldReferenceOperation field:
                    type = field.Type;
                    current = field.Instance;
                    continue;

                case IPropertyReferenceOperation property:
                    type = property.Type;
                    current = property.Instance;
                    continue;

                case IParameterReferenceOperation or ILocalReferenceOperation:
                    return current.Type;
            }

            break;
        }

        return type;
    }

    private static Write NamedWrite(IInvocationOperation call, IMethodSymbol named)
    {
        // An extension method called as one has no instance: its receiver is its first argument.
        bool extension = call.Instance is null && named.IsExtensionMethod && call.Arguments.Length > 0;
        IOperation? receiver = extension ? call.Arguments[0].Value : call.Instance;
        int first = extension ? 1 : 0;

        ITypeSymbol? store = Held(receiver) ?? named.ContainingType;
        ITypeSymbol? thing = store;

        if (call.Arguments.Length > first)
        {
            IOperation value = call.Arguments[first].Value;

            while (value is IConversionOperation { IsImplicit: true } conversion)
            {
                value = conversion.Operand;
            }

            thing = value.Type ?? thing;
        }

        return new Write(Root.Named, null, $"{named.ContainingType?.Name}.{named.Name}", isCall: true, call, thing, store);
    }

    /// <summary>
    /// Follows <paramref name="reference"/> back to where it starts, and says so when that is
    /// <c>this</c> or a parameter.
    /// </summary>
    /// <param name="reference">The written reference, or the receiver of a changing call.</param>
    /// <param name="operation">The operation the write is reported at.</param>
    /// <param name="viaMember">
    /// True when something was already dereferenced to get here. Assigning to the parameter itself
    /// rebinds a local name; writing a member of it changes what the caller holds.
    /// </param>
    /// <param name="called">The changing call, when there is one.</param>
    private static Write? Reached(IOperation reference, IOperation operation, bool viaMember, string? called = null)
    {
        string? outermost = null;
        ITypeSymbol? held = null;
        int steps = 0;
        IOperation current = reference;

        while (true)
        {
            switch (current)
            {
                case IFieldReferenceOperation { Field: { IsStatic: false } field, Instance: { } instance }:
                    outermost ??= field.Name;
                    held = field.Type;
                    steps++;
                    viaMember = true;
                    current = instance;
                    continue;

                case IPropertyReferenceOperation { Property: { IsStatic: false } property, Instance: { } instance }:
                    outermost ??= property.IsIndexer ? "this[]" : property.Name;

                    held = property.Type;
                    steps++;
                    viaMember = true;
                    current = instance;
                    continue;

                case IArrayElementReferenceOperation element:
                    outermost ??= "[]";
                    viaMember = true;
                    current = element.ArrayReference;
                    continue;

                case IConversionOperation conversion:
                    current = conversion.Operand;
                    continue;

                case IParenthesizedOperation parenthesized:
                    current = parenthesized.Operand;
                    continue;
            }

            break;
        }

        if (!viaMember)
        {
            return null;
        }

        string member = called is null
            ? outermost ?? string.Empty
            : outermost is null ? called : outermost + "." + called;

        switch (current)
        {
            case IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance }:
                // Acts.ActWritesOneThing: the thing is what the act holds. A field of its own
                // instance that is a type somebody wrote is a thing of its own; a counter, a flag
                // or a framework collection kept in a field is part of the instance.
                bool through = steps > 1 || (steps == 1 && called is not null);
                return new Write(
                    Root.OwnState,
                    null,
                    member,
                    called is not null,
                    operation,
                    through && held is not null && IsWritten(held) ? held : current.Type);

            // A struct passed by value is a copy: writing it changes nothing the caller holds.
            case IParameterReferenceOperation { Parameter: { } parameter }
                when !(parameter.Type.IsValueType && parameter.RefKind == RefKind.None):
                // What was handed in is the thing, however deep inside it the write lands:
                // context.Response.Headers and context.Response.StatusCode are both the context.
                return new Write(Root.Parameter, parameter, member, called is not null, operation, parameter.Type);

            default:
                return null;
        }
    }

    /// <summary>
    /// A type somebody wrote, as against one the framework supplies: not an array, a type
    /// parameter or anything under <c>System</c> or <c>Microsoft</c>.
    /// </summary>
    private static bool IsWritten(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol || type.SpecialType != SpecialType.None)
        {
            return false;
        }

        string ns = type.OriginalDefinition.ContainingNamespace?.ToDisplayString() ?? string.Empty;

        return !(ns.Equals("System", StringComparison.Ordinal)
            || ns.StartsWith("System.", StringComparison.Ordinal)
            || ns.Equals("Microsoft", StringComparison.Ordinal)
            || ns.StartsWith("Microsoft.", StringComparison.Ordinal));
    }

    /// <summary>
    /// A collection type of the framework that can be changed in place.
    /// </summary>
    /// <remarks>
    /// By namespace, on the static type of the receiver: <c>System.Collections</c> and the
    /// namespaces under it, except the immutable and frozen ones, whose "changing" members return a
    /// new value. A call on any other type is not classified here; whether it writes is a question
    /// about that type, which this method cannot see into.
    /// </remarks>
    private static bool IsCollection(ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol)
        {
            return false;
        }

        string? ns = type.OriginalDefinition.ContainingNamespace?.ToDisplayString();

        return ns is not null
            && (ns.Equals("System.Collections", StringComparison.Ordinal) || ns.StartsWith("System.Collections.", StringComparison.Ordinal))
            && !ns.Equals("System.Collections.Immutable", StringComparison.Ordinal)
            && !ns.Equals("System.Collections.Frozen", StringComparison.Ordinal);
    }

    /// <summary>A type's name as metadata has it: namespace, dots, and nesting, with no arguments.</summary>
    private static string MetadataName(INamedTypeSymbol type)
    {
        string name = type.OriginalDefinition.Name;

        for (INamedTypeSymbol? outer = type.ContainingType; outer is not null; outer = outer.ContainingType)
        {
            name = outer.Name + "." + name;
        }

        string space = type.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() + "." : string.Empty;
        return space + name;
    }
}
