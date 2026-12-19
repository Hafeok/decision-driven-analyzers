using System;
using System.Globalization;

namespace DecisionDriven.Analyzers.Ledger;

/// <summary>
/// The tolerance a decision sets on a measure.
/// </summary>
/// <remarks>
/// <para>
/// <c>MeasuredRules.ToleranceIsOnADecision</c>. A measure is a number between 0 and 1: sites over
/// opportunities. A tolerance says how much of it is acceptable, as a maximum or a minimum, and
/// where: an assembly name, a prefix of assembly names, or everywhere when no scope is given.
/// </para>
/// <para>
/// Written on one line, <c>&lt;measure&gt; max|min &lt;number&gt; [&lt;scope&gt;]</c>, which is the
/// form the interim front matter carries and the form the generated type's constants repeat.
/// </para>
/// </remarks>
internal sealed class Tolerance
{
    private Tolerance(string measure, bool isMax, double value, string scope)
    {
        Measure = measure;
        IsMax = isMax;
        Value = value;
        Scope = scope;
    }

    /// <summary>The measure's id, as the facts name it.</summary>
    internal string Measure { get; }

    /// <summary>True for a maximum; false for a minimum.</summary>
    internal bool IsMax { get; }

    /// <summary>Between 0 and 1.</summary>
    internal double Value { get; }

    /// <summary>An assembly name or a prefix of assembly names. Empty covers every assembly.</summary>
    internal string Scope { get; }

    /// <summary>"max" or "min".</summary>
    internal string Bound => IsMax ? "max" : "min";

    /// <summary>The value as it is written: invariant, and round-trippable.</summary>
    internal string ValueText => Value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>Reads one tolerance line, or returns null when it is not one.</summary>
    internal static Tolerance? Parse(string? text)
    {
        string[] parts = (text ?? string.Empty).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length is < 3 or > 4
            || parts[1] is not ("max" or "min")
            || !double.TryParse(parts[2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value)
            || value < 0
            || value > 1)
        {
            return null;
        }

        return new Tolerance(parts[0], parts[1] == "max", value, parts.Length == 4 ? parts[3] : string.Empty);
    }
}
