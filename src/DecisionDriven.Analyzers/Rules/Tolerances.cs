using System;
using System.Collections.Generic;
using DecisionDriven.Analyzers.Ledger;
using Microsoft.CodeAnalysis;

namespace DecisionDriven.Analyzers.Rules;

/// <summary>
/// The tolerances the decisions in this compilation set, as a measured rule reads them.
/// </summary>
/// <remarks>
/// <para>
/// <c>MeasuredRules.ToleranceIsOnADecision</c>. The generator carries a decision's tolerance on its
/// type as a constant, so a rule reads it from the compilation and does no I/O of its own
/// (<c>MeasuredRules.FactsArriveAsAnAdditionalFile</c>). Only a type the generator emitted counts
/// (<c>DecisionsAsTypes.AttributeArgumentsMustBeGenerated</c>): a tolerance typed by hand into a
/// look-alike class sets nothing.
/// </para>
/// <para>
/// Only a tolerance on an accepted decision binds. The generator marks an unaccepted or revoked
/// decision <c>[Obsolete]</c>, and that is what is read here.
/// </para>
/// </remarks>
internal sealed class Tolerances
{
    private const string Constant = "Tolerance";

    private readonly List<Entry> entries;

    private Tolerances(List<Entry> entries)
    {
        this.entries = entries;
    }

    /// <summary>True when no decision in the compilation sets a tolerance.</summary>
    internal bool None => entries.Count == 0;

    internal static Tolerances Read(Compilation compilation)
    {
        List<Entry> entries = new List<Entry>();
        GeneratedDecisions generated = new GeneratedDecisions(compilation);

        INamespaceSymbol? ledger = compilation.Assembly.GlobalNamespace;

        foreach (string part in GeneratedDecisions.LedgerNamespacePrefix.TrimEnd('.').Split('.'))
        {
            ledger = Child(ledger, part);
        }

        if (ledger is null)
        {
            return new Tolerances(entries);
        }

        foreach (INamespaceSymbol ns in ledger.GetNamespaceMembers())
        {
            foreach (INamedTypeSymbol set in ns.GetTypeMembers())
            {
                foreach (INamedTypeSymbol decision in set.GetTypeMembers())
                {
                    if (Declared(decision) is { } tolerance && generated.Classify(decision) == GeneratedDecisions.Verdict.Generated)
                    {
                        entries.Add(new Entry(tolerance, $"{set.Name}.{decision.Name}", State(decision)));
                    }
                }
            }
        }

        return new Tolerances(entries);
    }

    /// <summary>
    /// The tolerance that governs <paramref name="measure"/> in <paramref name="assembly"/>.
    /// </summary>
    /// <remarks>
    /// The tightest accepted one that covers the assembly. With none accepted, an unaccepted one is
    /// returned so that the rule can say a tolerance is proposed and not yet binding. A revoked
    /// decision sets nothing.
    /// </remarks>
    internal Entry? For(string measure, string assembly)
    {
        Entry? best = null;

        foreach (Entry entry in entries)
        {
            if (entry.Acceptance == Acceptance.Revoked
                || !string.Equals(entry.Tolerance.Measure, measure, StringComparison.Ordinal)
                || !assembly.StartsWith(entry.Tolerance.Scope, StringComparison.Ordinal))
            {
                continue;
            }

            if (best is null || Tighter(entry, best))
            {
                best = entry;
            }
        }

        return best;
    }

    /// <summary>The measures some accepted tolerance covers in <paramref name="assembly"/>.</summary>
    internal IEnumerable<Entry> Binding(string assembly)
    {
        HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (Entry entry in entries)
        {
            if (entry.Acceptance == Acceptance.Accepted
                && assembly.StartsWith(entry.Tolerance.Scope, StringComparison.Ordinal)
                && seen.Add(entry.Tolerance.Measure)
                && For(entry.Tolerance.Measure, assembly) is { } governing)
            {
                yield return governing;
            }
        }
    }

    /// <summary>An accepted tolerance beats an unaccepted one; between two of a kind, the stricter wins.</summary>
    private static bool Tighter(Entry candidate, Entry current)
    {
        if (candidate.Acceptance != current.Acceptance)
        {
            return candidate.Acceptance == Acceptance.Accepted;
        }

        // A maximum and a minimum on one measure do not compare; the first one read stands.
        if (candidate.Tolerance.IsMax != current.Tolerance.IsMax)
        {
            return false;
        }

        return candidate.Tolerance.IsMax
            ? candidate.Tolerance.Value < current.Tolerance.Value
            : candidate.Tolerance.Value > current.Tolerance.Value;
    }

    private static Tolerance? Declared(INamedTypeSymbol decision)
    {
        foreach (ISymbol member in decision.GetMembers(Constant))
        {
            if (member is IFieldSymbol { IsConst: true, ConstantValue: string text })
            {
                return Tolerance.Parse(text);
            }
        }

        return null;
    }

    private static Acceptance State(INamedTypeSymbol decision)
    {
        foreach (AttributeData attribute in decision.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() == "System.ObsoleteAttribute")
            {
                // DecisionsAsTypes.RevokedEmitsErrorObsolete: error: true is revoked.
                return attribute.ConstructorArguments.Length > 1 && attribute.ConstructorArguments[1].Value is true
                    ? Acceptance.Revoked
                    : Acceptance.Unaccepted;
            }
        }

        return Acceptance.Accepted;
    }

    private static INamespaceSymbol? Child(INamespaceSymbol? parent, string name)
    {
        if (parent is not null)
        {
            foreach (INamespaceSymbol child in parent.GetNamespaceMembers())
            {
                if (child.Name == name)
                {
                    return child;
                }
            }
        }

        return null;
    }

    /// <summary>Where a decision stands.</summary>
    internal enum Acceptance
    {
        /// <summary>The tip version carries an unrevoked acceptance.</summary>
        Accepted,

        /// <summary>Filed, and nobody has accepted it.</summary>
        Unaccepted,

        /// <summary>Revoked with no successor.</summary>
        Revoked,
    }

    /// <summary>One decision's tolerance.</summary>
    internal sealed class Entry
    {
        internal Entry(Tolerance tolerance, string decision, Acceptance acceptance)
        {
            Tolerance = tolerance;
            Decision = decision;
            Acceptance = acceptance;
        }

        internal Tolerance Tolerance { get; }

        /// <summary>The decision, as code cites it: <c>&lt;Set&gt;.&lt;Key&gt;</c>.</summary>
        internal string Decision { get; }

        internal Acceptance Acceptance { get; }

        /// <summary>True when <paramref name="value"/> is outside this tolerance.</summary>
        internal bool Exceeded(double value) => Tolerance.IsMax ? value > Tolerance.Value : value < Tolerance.Value;
    }
}
