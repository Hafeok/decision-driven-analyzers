using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DecisionDriven.Analyzers.Rules;

/// <summary>
/// What an act rule made of one type: how many of its acts the rule's question was asked of, and
/// what it found.
/// </summary>
/// <remarks>
/// <c>MeasuredRules.RulesReportTheActFacts</c>. Each act rule examines a type into one of these and
/// reports what is in it; DD0032 examines the same type with the same code and counts what is in
/// it. That is what makes the measure and the rule one reading.
/// </remarks>
internal sealed class ActCount
{
    /// <summary>One thing a rule found.</summary>
    internal readonly struct Finding
    {
        internal Finding(ISymbol symbol, Location location, string text, string decide)
        {
            Symbol = symbol;
            Location = location;
            Text = text;
            Decide = decide;
        }

        /// <summary>The act, or the type where the finding is about its acts together.</summary>
        internal ISymbol Symbol { get; }

        /// <summary>Where it is reported.</summary>
        internal Location Location { get; }

        /// <summary>The finding.</summary>
        internal string Text { get; }

        /// <summary>The design change it asks for.</summary>
        internal string Decide { get; }
    }

    /// <summary>The acts the question was asked of.</summary>
    internal int Opportunities { get; set; }

    internal List<Finding> Findings { get; } = new List<Finding>();

    /// <summary>
    /// True when the act changes something: its own instance, what a parameter holds, a thing it
    /// holds, through a member named as writing, or outside the process.
    /// </summary>
    internal static bool Writes(ActBodies.Summary summary) =>
        summary.Own is not null || summary.Parameters.Count > 0 || summary.Things.Count > 0 || summary.Named is not null
        || summary.Outside is not null;

    internal void Add(ISymbol symbol, Location location, string text, string decide) =>
        Findings.Add(new Finding(symbol, location, text, decide));

    /// <summary>Reports every finding under the rule's descriptor.</summary>
    internal void Report(SymbolAnalysisContext context, DiagnosticDescriptor descriptor)
    {
        foreach (Finding finding in Findings)
        {
            context.ReportDiagnostic(Diagnostic.Create(descriptor, finding.Location, finding.Text, finding.Decide));
        }
    }
}
