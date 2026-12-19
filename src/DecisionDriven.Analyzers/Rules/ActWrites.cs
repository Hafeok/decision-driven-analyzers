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
    }

    /// <summary>One write.</summary>
    internal readonly struct Write
    {
        internal Write(Root root, IParameterSymbol? parameter, string member, bool isCall, IOperation operation)
        {
            Root = root;
            Parameter = parameter;
            Member = member;
            IsCall = isCall;
            Operation = operation;
        }

        internal Root Root { get; }

        /// <summary>The parameter written through, when <see cref="Root"/> is a parameter.</summary>
        internal IParameterSymbol? Parameter { get; }

        /// <summary>What was written, as a reader of the code would name it.</summary>
        internal string Member { get; }

        /// <summary>True when the write is a call that changes a collection, not an assignment.</summary>
        internal bool IsCall { get; }

        internal IOperation Operation { get; }
    }

    /// <summary>The write <paramref name="operation"/> makes, or null when it makes none.</summary>
    internal static Write? Classify(IOperation operation)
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
        IOperation current = reference;

        while (true)
        {
            switch (current)
            {
                case IFieldReferenceOperation { Field: { IsStatic: false } field, Instance: { } instance }:
                    outermost ??= field.Name;
                    viaMember = true;
                    current = instance;
                    continue;

                case IPropertyReferenceOperation { Property: { IsStatic: false } property, Instance: { } instance }:
                    outermost ??= property.IsIndexer ? "this[]" : property.Name;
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
                return new Write(Root.OwnState, null, member, called is not null, operation);

            // A struct passed by value is a copy: writing it changes nothing the caller holds.
            case IParameterReferenceOperation { Parameter: { } parameter }
                when !(parameter.Type.IsValueType && parameter.RefKind == RefKind.None):
                return new Write(Root.Parameter, parameter, member, called is not null, operation);

            default:
                return null;
        }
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
}
