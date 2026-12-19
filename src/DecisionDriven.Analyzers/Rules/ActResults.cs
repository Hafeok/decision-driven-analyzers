using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace DecisionDriven.Analyzers.Rules;

/// <summary>
/// The types an assembly has declared to state how an act ended.
/// </summary>
/// <remarks>
/// <c>Acts.ActResultIsDeclared</c>. <c>[assembly: ActResult(typeof(Result&lt;&gt;), decision)]</c>
/// names one; an open generic is named once and covers its constructions, and an interface or a
/// base class covers what implements or derives from it. The package ships no result type of its
/// own, because it is development-time only (<c>TwoPackages.DevelopmentTimeOnly</c>).
/// </remarks>
internal sealed class ActResults
{
    private const string Tasks = "System.Threading.Tasks";

    private readonly List<INamedTypeSymbol> declared;

    private ActResults(List<INamedTypeSymbol> declared)
    {
        this.declared = declared;
    }

    /// <summary>True when the assembly declared no result type at all.</summary>
    internal bool None => declared.Count == 0;

    internal static ActResults Read(Compilation compilation)
    {
        List<INamedTypeSymbol> declared = new List<INamedTypeSymbol>();

        foreach (AttributeData attribute in Markers.All(compilation.Assembly, Markers.ActResult))
        {
            if (attribute.ConstructorArguments.Length > 0
                && attribute.ConstructorArguments[0].Value is INamedTypeSymbol { TypeKind: not TypeKind.Error } result)
            {
                declared.Add(result.OriginalDefinition);
            }
        }

        return new ActResults(declared);
    }

    /// <summary>
    /// True when <paramref name="returned"/> is a declared result, directly or as the <c>T</c> of
    /// <c>Task&lt;T&gt;</c> or <c>ValueTask&lt;T&gt;</c>.
    /// </summary>
    internal bool States(ITypeSymbol returned)
    {
        ITypeSymbol value = returned is INamedTypeSymbol { Arity: 1, Name: "Task" or "ValueTask" } task
            && task.ContainingNamespace?.ToDisplayString() == Tasks
            ? task.TypeArguments[0]
            : returned;

        for (ITypeSymbol? current = value; current is not null; current = current.BaseType)
        {
            if (IsDeclared(current))
            {
                return true;
            }
        }

        foreach (INamedTypeSymbol implemented in value.AllInterfaces)
        {
            if (IsDeclared(implemented))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The declared result types, as a finding names them.</summary>
    internal string Describe()
    {
        List<string> names = new List<string>();

        foreach (INamedTypeSymbol result in declared)
        {
            names.Add("'" + result.ToDisplayString(Display.Format) + "'");
        }

        return string.Join(" or ", names);
    }

    /// <summary>
    /// What a method returns when it returns no value: <c>void</c>, <c>Task</c> or
    /// <c>ValueTask</c>. Null when it returns one.
    /// </summary>
    internal static string? Nothing(IMethodSymbol method)
    {
        if (method.ReturnsVoid)
        {
            return "void";
        }

        return method.ReturnType is INamedTypeSymbol { Arity: 0, Name: "Task" or "ValueTask" } task
            && task.ContainingNamespace?.ToDisplayString() == Tasks
            ? task.Name
            : null;
    }

    private bool IsDeclared(ITypeSymbol type)
    {
        foreach (INamedTypeSymbol result in declared)
        {
            if (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, result))
            {
                return true;
            }
        }

        return false;
    }
}
