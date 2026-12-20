using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DecisionDriven.Analyzers.Rules;

/// <summary>
/// The namespaces an assembly has declared to hold its acts.
/// </summary>
/// <remarks>
/// <c>Acts.ActsAreDeclared</c>. <c>[assembly: Acts(prefix, decision)]</c> names them, a list
/// names single methods (<c>Acts.ActsAreListed</c>), and an
/// assembly that has declared none has no acts: every rule about acts is silent in it, the way the
/// model rules are silent where no <c>[DomainModel]</c> was declared.
/// </remarks>
internal sealed class ActNamespaces
{
    private const string ActsMetadata = "build_metadata.AdditionalFiles.DdActs";

    private readonly DomainModelNamespaces declared;
    private readonly HashSet<string> listed;
    private readonly HashSet<string> listedTypes;

    private ActNamespaces(DomainModelNamespaces declared, HashSet<string> listed)
    {
        this.declared = declared;
        this.listed = listed;
        listedTypes = new HashSet<string>(StringComparer.Ordinal);

        foreach (string method in listed)
        {
            if (ActList.TypeOf(method) is { } type)
            {
                listedTypes.Add(type);
            }
        }
    }

    /// <summary>True when the assembly declared no acts at all.</summary>
    internal bool None => declared.None && listed.Count == 0;

    /// <summary>
    /// The acts an assembly declared: by namespace on the assembly, and one by one in the lists it
    /// was given.
    /// </summary>
    /// <remarks>
    /// <c>Acts.ActsAreListed</c>: a list is an additional file marked <c>DdActs</c>, and it declares
    /// its methods only when it cites a decision. One that cites none is a proposal nobody has
    /// taken, and it is read as if it were not there.
    /// </remarks>
    internal static ActNamespaces Read(Compilation compilation, AnalyzerOptions options, CancellationToken cancellation)
    {
        HashSet<string> listed = new HashSet<string>(StringComparer.Ordinal);

        foreach (AdditionalText file in options.AdditionalFiles)
        {
            if (options.AnalyzerConfigOptionsProvider.GetOptions(file).TryGetValue(ActsMetadata, out string? kind)
                && !string.IsNullOrWhiteSpace(kind)
                && file.GetText(cancellation) is { } text
                && ActList.Parse(text.ToString()) is { Decision: not null } list)
            {
                listed.UnionWith(list.Methods);
            }
        }

        return new ActNamespaces(DomainModelNamespaces.Read(compilation, Markers.Acts), listed);
    }

    /// <summary>
    /// True when <paramref name="type"/> has acts: it is in a declared namespace, or a list names
    /// one of its methods.
    /// </summary>
    internal bool Holds(INamedTypeSymbol type) =>
        declared.Contains(type)
        || (listedTypes.Count > 0
            && type.OriginalDefinition.GetDocumentationCommentId() is { } id
            && listedTypes.Contains(id));

    /// <summary>
    /// True when <paramref name="method"/> is an act: an ordinary, non-private method of a type that
    /// is not nested, in a declared namespace or named in a list.
    /// </summary>
    /// <remarks>
    /// A private method is how an act is written, not an act of its own, and what it writes is read
    /// as its caller's. Constructors, accessors and operators are not acts: a constructor builds the
    /// value before anyone holds it, and a setter is DD0019's question. A list does not change what
    /// can be an act, only which of them are: naming a private method in one declares nothing.
    /// </remarks>
    internal bool IsAct(IMethodSymbol method) =>
        method.MethodKind == MethodKind.Ordinary
        && method.DeclaredAccessibility != Accessibility.Private
        && !method.IsImplicitlyDeclared
        && method.ContainingType is { ContainingType: null } type
        && (declared.Contains(type)
            || (listed.Count > 0
                && method.OriginalDefinition.GetDocumentationCommentId() is { } id
                && listed.Contains(id)));
}
