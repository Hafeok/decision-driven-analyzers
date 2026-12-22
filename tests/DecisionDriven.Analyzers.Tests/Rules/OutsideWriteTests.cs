using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using DecisionDriven.Analyzers.Rules;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace DecisionDriven.Analyzers.Tests.Rules;

/// <summary>
/// <c>Acts.OutsideWritesAreWrites</c>: a call that changes something outside the process is a
/// write to the act rules, as it is to the proposal of acts.
/// </summary>
public sealed class OutsideWriteTests
{
    private const string Types = "public sealed class Outcome { } ";

    [Fact]
    public void An_act_that_only_writes_a_file_is_asked_how_it_ended()
    {
        Diagnostic diagnostic = Assert.Single(Run(
            new UnstatedOutcomeAnalyzer(),
            "public sealed class Archive { public int Drop(string name) { System.IO.File.Delete(name); return 1; } }"));

        Assert.Equal("DD0025", diagnostic.Id);
        Assert.StartsWith(
            "'Consumer.Orders.Archive.Drop' writes the file system, calling 'File.Delete' and returns 'int', which does not say how the act ended. ",
            diagnostic.GetMessage(),
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_write_counts_through_a_private_method_and_a_read_does_not()
    {
        Diagnostic diagnostic = Assert.Single(Run(
            new UnstatedOutcomeAnalyzer(),
            "public sealed class Archive { "
            + "public int Drop(string name) { Remove(name); return 1; } "
            + "public bool Has(string name) => System.IO.File.Exists(name); "
            + "public string Load(string name) => System.IO.File.ReadAllText(name); "
            + "private static void Remove(string name) { System.IO.File.Delete(name); } }"));

        Assert.StartsWith(
            "'Consumer.Orders.Archive.Drop' writes the file system, calling 'File.Delete', in 'Remove' and returns 'int'",
            diagnostic.GetMessage(),
            StringComparison.Ordinal);
    }

    [Fact]
    public void An_act_that_only_writes_outside_and_returns_nothing_is_reported_here_and_not_by_DD0024()
    {
        const string Source = "public sealed class Archive { public void Drop(string name) { System.IO.File.Delete(name); } }";

        Assert.StartsWith(
            "'Consumer.Orders.Archive.Drop' writes the file system, calling 'File.Delete' and returns void, which does not say how the act ended. ",
            Assert.Single(Run(new UnstatedOutcomeAnalyzer(), Source)).GetMessage(),
            StringComparison.Ordinal);
        Assert.Empty(Run(new UnreturnedChangeAnalyzer(), Source));

        // With a change to its own state as well, the fault is DD0024's and is said once.
        const string Both = "public sealed class Archive { private int dropped; public void Drop(string name) { System.IO.File.Delete(name); dropped++; } }";
        Assert.Empty(Run(new UnstatedOutcomeAnalyzer(), Both));
        Assert.Single(Run(new UnreturnedChangeAnalyzer(), Both));
    }

    [Fact]
    public void An_act_that_returns_the_declared_result_is_not_reported()
    {
        Assert.Empty(Run(
            new UnstatedOutcomeAnalyzer(),
            "public sealed class Archive { public Outcome Drop(string name) { System.IO.File.Delete(name); return new Outcome(); } }"));
    }

    [Fact]
    public void A_concern_carried_beside_a_write_outside_the_process_is_reported()
    {
        Diagnostic diagnostic = Assert.Single(Run(
            new InlineConcernAnalyzer(),
            "public sealed class Archive { "
            + "public Outcome Drop(string name) { System.IO.File.Delete(name); System.Diagnostics.Activity.Current?.AddTag(\"k\", name); return new Outcome(); } }"));

        Assert.Equal("DD0027", diagnostic.Id);
        Assert.StartsWith(
            "'Consumer.Orders.Archive.Drop' writes the file system, calling 'File.Delete' and carries observability inline: it ",
            diagnostic.GetMessage(),
            StringComparison.Ordinal);
    }

    [Fact]
    public void It_is_a_write_and_not_a_thing()
    {
        // Two kinds of write outside the process are not two things, and nothing is unreturned:
        // what changed is not in the process to hand back.
        const string Source =
            "public sealed class Archive { public Outcome Move(string name) { System.IO.File.Delete(name); System.Diagnostics.Process.Start(name); return new Outcome(); } }";

        Assert.Empty(Run(new WriteSpreadAnalyzer(), Source));
        Assert.Empty(Run(new UnreturnedChangeAnalyzer(), Source));
    }

    [Fact]
    public void The_count_asks_an_act_that_only_writes_outside_the_process()
    {
        Dictionary<string, Diagnostic> facts = Run(
                new ActFactsAnalyzer(),
                "public sealed class Archive { "
                + "public int Drop(string name) { System.IO.File.Delete(name); return 1; } "
                + "public string Load(string name) => System.IO.File.ReadAllText(name); }",
                actFacts: true)
            .ToDictionary(diagnostic => diagnostic.Properties["measure"]!, StringComparer.Ordinal);

        // Drop is asked by every rule; Load reads and is asked by none.
        Assert.All(facts.Values, fact => Assert.Equal("1", fact.Properties["opportunities"]));
        Assert.Equal("1", facts["acts.unstated-outcome"].Properties["sites"]);
        Assert.Equal("0", facts["acts.unreturned-change"].Properties["sites"]);
    }

    private static ImmutableArray<Diagnostic> Run(DiagnosticAnalyzer analyzer, string members, bool actFacts = false) =>
        RuleHarness.Run(
            analyzer,
            ContractSource.File(
                "namespace Consumer.Orders { " + Types + members + " }",
                "[assembly: global::DecisionDriven.Acts(\"Consumer.Orders\", " + ContractSource.Decision + ")]"
                + "[assembly: global::DecisionDriven.ActResult(typeof(Consumer.Orders.Outcome), " + ContractSource.Decision + ")]"),
            assemblyName: "Consumer",
            actFacts: actFacts);
}
