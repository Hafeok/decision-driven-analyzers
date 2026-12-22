using DecisionDriven.Analyzers.Rules;

namespace DecisionDriven.Report.Acts;

/// <summary>
/// The catalogue of writes outside the process, opened by what a solution declares.
/// </summary>
internal static class DeclaredWrites
{
    /// <summary>
    /// What a call changes outside the process, or null: a declared store or integration by its
    /// name where the type is under its prefix, and the catalogue's kind otherwise.
    /// </summary>
    /// <remarks>
    /// A declared prefix opens the catalogue: a member of a type under it whose name starts with a
    /// writing verb is a write, which is how a data library this does not know is named
    /// (<c>MeasuredRules.MeasureInputsAreDeclared</c>).
    /// </remarks>
    internal static string? Kind(string type, string member, Facts.Declarations declared)
    {
        if (declared.For(type) is { } dependency)
        {
            return OutsideWrites.Kind(type, member) is not null || OutsideWrites.IsVerb(member) ? dependency.Name : null;
        }

        return OutsideWrites.Kind(type, member);
    }
}
