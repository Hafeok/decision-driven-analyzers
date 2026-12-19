using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DecisionDriven.Analyzers.Rules;

/// <summary>
/// A list of members or types a consumer named in an MSBuild property.
/// </summary>
/// <remarks>
/// <para>
/// <c>TwoPackages.ConfigurationViaMsBuildProperties</c>. An entry is <c>Namespace.Type.Member</c>,
/// <c>Namespace.Type.*</c> for every member, <c>Namespace.Type.new</c> for its constructors, or
/// <c>Namespace.Type</c> where a list names types. A generic type is written without its
/// parameters. An entry that names an interface or a base class covers what implements or derives
/// from it.
/// </para>
/// <para>
/// The compiler's analyzer config parser reads everything after a <c>;</c> as a comment, so the
/// package's targets rewrite each list into <c>_DecisionDriven&lt;Property&gt;</c> with <c>,</c>,
/// as they do for <c>ArchContractTypeAssemblies</c>. Both keys are read, so options supplied by
/// something other than the package still arrive.
/// </para>
/// </remarks>
internal sealed class NamedMembers
{
    /// <summary>Types named with their namespaces and containing types, and no type parameters.</summary>
    private static readonly SymbolDisplayFormat Plain = new SymbolDisplayFormat(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces);

    private readonly HashSet<string> names;

    private NamedMembers(HashSet<string> names)
    {
        this.names = names;
    }

    /// <summary>A list that names nothing.</summary>
    internal static NamedMembers Empty { get; } = new NamedMembers(new HashSet<string>(StringComparer.Ordinal));

    /// <summary>
    /// Reads <paramref name="property"/>, added to <paramref name="defaults"/>.
    /// </summary>
    internal static NamedMembers Read(AnalyzerConfigOptions options, string property, params string[] defaults)
    {
        HashSet<string> names = new HashSet<string>(defaults, StringComparer.Ordinal);

        string? value =
            options.TryGetValue("build_property._DecisionDriven" + property, out string? rewritten) && rewritten is { Length: > 0 }
                ? rewritten
                : options.TryGetValue("build_property." + property, out string? raw) ? raw : null;

        foreach (string entry in (value ?? string.Empty).Split(';', ','))
        {
            string trimmed = entry.Trim();

            if (trimmed.Length > 0)
            {
                names.Add(trimmed);
            }
        }

        return new NamedMembers(names);
    }

    /// <summary>True when the list names <paramref name="method"/>, on its own type or on one it implements or overrides.</summary>
    internal bool Names(IMethodSymbol method)
    {
        if (names.Count == 0 || method.ContainingType is not { } declaring)
        {
            return false;
        }

        string member = method.MethodKind == MethodKind.Constructor ? "new" : method.Name;

        for (INamedTypeSymbol? current = declaring; current is not null; current = current.BaseType)
        {
            if (Has(current, member))
            {
                return true;
            }
        }

        foreach (INamedTypeSymbol implemented in declaring.AllInterfaces)
        {
            if (Has(implemented, member))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True when the list names <paramref name="type"/>, a base of it or an interface it implements.</summary>
    internal bool NamesType(ITypeSymbol? type)
    {
        if (names.Count == 0 || type is null)
        {
            return false;
        }

        for (ITypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            if (names.Contains(current.OriginalDefinition.ToDisplayString(Plain)))
            {
                return true;
            }
        }

        foreach (INamedTypeSymbol implemented in type.AllInterfaces)
        {
            if (names.Contains(implemented.OriginalDefinition.ToDisplayString(Plain)))
            {
                return true;
            }
        }

        return false;
    }

    private bool Has(INamedTypeSymbol type, string member)
    {
        string name = type.OriginalDefinition.ToDisplayString(Plain);

        return names.Contains(name + "." + member) || names.Contains(name + ".*");
    }
}
