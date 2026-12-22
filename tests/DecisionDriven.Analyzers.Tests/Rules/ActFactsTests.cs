using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using DecisionDriven.Analyzers.Rules;
using Microsoft.CodeAnalysis;
using Xunit;

namespace DecisionDriven.Analyzers.Tests.Rules;

/// <summary>
/// DD0032: what the act rules counted, said once per measure and assembly.
/// </summary>
public sealed class ActFactsTests
{
    private const string Types =
        "public sealed class Order { public int Total { get; set; } } "
        + "public sealed class Invoice { public int Sum { get; set; } } "
        + "public sealed class Outcome { } ";

    // Close changes its parameter and returns nothing. Price changes two things and returns one.
    // Mark changes one and returns it. Read changes nothing. Fail throws.
    private const string Handler =
        "public sealed class Handler { "
        + "public void Close(Order order) { order.Total = 1; } "
        + "public Order Price(Order order, Invoice invoice) { order.Total = 2; invoice.Sum = 2; return order; } "
        + "public Outcome Mark(Order order) { order.Total = 3; return new Outcome(); } "
        + "public int Read(Order order) => order.Total; "
        + "public int Fail() { throw new System.InvalidOperationException(); } }";

    [Fact]
    public void The_message_is_exactly_this()
    {
        Diagnostic diagnostic = Facts(Handler)["acts.unreturned-change"];

        Assert.Equal("DD0032", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Info, diagnostic.Severity);
        Assert.Equal(Location.None, diagnostic.Location);
        Assert.Equal(
            "'Consumer': acts.unreturned-change counts 3 of 3 acts. This line is for the facts command, "
            + "which reads it from the compiler's error log; there is nothing to decide here.",
            diagnostic.GetMessage());
    }

    [Fact]
    public void Each_measure_counts_the_acts_its_rule_asks_and_the_ones_it_finds()
    {
        Dictionary<string, Diagnostic> facts = Facts(Handler);

        // Three acts change something, and each changes what a parameter holds.
        Assert.Equal((3, 3), Count(facts["acts.unreturned-change"]));

        // Price writes an order and an invoice.
        Assert.Equal((1, 3), Count(facts["acts.write-spread"]));

        // Nothing logs or retries.
        Assert.Equal((0, 3), Count(facts["acts.mixed-concern"]));

        // Three change something and one throws. Mark returns the declared result; Close is left
        // to DD0024; Price and Fail do not say how they ended.
        Assert.Equal((2, 4), Count(facts["acts.unstated-outcome"]));
    }

    [Fact]
    public void A_site_is_the_act_with_what_its_rule_said_about_it()
    {
        Diagnostic spread = Facts(Handler)["acts.write-spread"];

        Assert.Equal(
            "M:Consumer.Orders.Handler.Price(Consumer.Orders.Order,Consumer.Orders.Invoice)\t'Consumer.Orders.Handler.Price' writes 'Order' and 'Invoice'",
            spread.Properties["site.0"]);
        Assert.Equal("Consumer", spread.Properties["assembly"]);
        Assert.Equal("acts.write-spread", spread.Properties["measure"]);
    }

    [Fact]
    public void The_count_is_what_the_rule_itself_reports()
    {
        // The same source through DD0026: one finding, on the act DD0032 names as the site.
        Diagnostic reported = Assert.Single(RuleHarness.Run(new WriteSpreadAnalyzer(), Source(Handler, result: true), assemblyName: "Consumer"));

        Assert.StartsWith(Facts(Handler)["acts.write-spread"].Properties["site.0"]!.Split('\t')[1], reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void An_act_that_cites_a_decision_is_neither_counted_nor_a_site()
    {
        string excused = Handler.Replace(
            "public Order Price(",
            "[global::DecisionDriven.DesignDecision(typeof(object))] public Order Price(",
            StringComparison.Ordinal);

        Assert.Equal((0, 2), Count(Facts(excused)["acts.write-spread"]));
    }

    [Fact]
    public void With_no_result_declared_the_outcome_is_not_counted_and_with_no_acts_nothing_is_said()
    {
        Assert.DoesNotContain("acts.unstated-outcome", Facts(Handler, result: false).Keys);
        Assert.Equal(3, Facts(Handler, result: false).Count);

        Assert.Empty(RuleHarness.Run(
            new ActFactsAnalyzer(),
            ContractSource.File("namespace Consumer.Orders { " + Types + Handler + " }"),
            assemblyName: "Consumer",
            actFacts: true));
    }

    private static string Source(string members, bool result) =>
        ContractSource.File(
            "namespace Consumer.Orders { " + Types + members + " }",
            "[assembly: global::DecisionDriven.Acts(\"Consumer.Orders\", " + ContractSource.Decision + ")]"
            + (result ? "[assembly: global::DecisionDriven.ActResult(typeof(Consumer.Orders.Outcome), " + ContractSource.Decision + ")]" : string.Empty));

    private static Dictionary<string, Diagnostic> Facts(string members, bool result = true) =>
        RuleHarness.Run(new ActFactsAnalyzer(), Source(members, result), assemblyName: "Consumer", actFacts: true)
            .ToDictionary(diagnostic => diagnostic.Properties["measure"]!, StringComparer.Ordinal);

    private static (int Sites, int Opportunities) Count(Diagnostic diagnostic) =>
        (int.Parse(diagnostic.Properties["sites"]!, System.Globalization.CultureInfo.InvariantCulture),
         int.Parse(diagnostic.Properties["opportunities"]!, System.Globalization.CultureInfo.InvariantCulture));
}
