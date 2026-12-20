using Microsoft.CodeAnalysis;

namespace DecisionDriven.Analyzers.Rules;

/// <summary>
/// The namespaces an assembly has declared to hold its acts.
/// </summary>
/// <remarks>
/// <c>Acts.ActsAreDeclared</c>. <c>[assembly: Acts(prefix, decision)]</c> names them, and an
/// assembly that has declared none has no acts: every rule about acts is silent in it, the way the
/// model rules are silent where no <c>[DomainModel]</c> was declared.
/// </remarks>
internal sealed class ActNamespaces
{
    private readonly DomainModelNamespaces declared;

    private ActNamespaces(DomainModelNamespaces declared)
    {
        this.declared = declared;
    }

    /// <summary>True when the assembly declared no acts at all.</summary>
    internal bool None => declared.None;

    internal static ActNamespaces Read(Compilation compilation) =>
        new ActNamespaces(DomainModelNamespaces.Read(compilation, Markers.Acts));

    /// <summary>True when <paramref name="type"/> is in a namespace declared to hold acts.</summary>
    internal bool Holds(INamedTypeSymbol type) => declared.Contains(type);

    /// <summary>
    /// True when <paramref name="method"/> is an act: an ordinary, non-private method of a type in
    /// a declared namespace.
    /// </summary>
    /// <remarks>
    /// A private method is how an act is written, not an act of its own, and what it writes is read
    /// as its caller's. Constructors, accessors and operators are not acts: a constructor builds the
    /// value before anyone holds it, and a setter is DD0019's question.
    /// </remarks>
    internal bool IsAct(IMethodSymbol method) =>
        method.MethodKind == MethodKind.Ordinary
        && method.DeclaredAccessibility != Accessibility.Private
        && !method.IsImplicitlyDeclared
        && method.ContainingType is { ContainingType: null } type
        && Holds(type);
}
