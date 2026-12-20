using System;
using System.Collections.Immutable;
using System.Linq;
using DecisionDriven.Analyzers.Rules;
using Microsoft.CodeAnalysis;
using Xunit;

namespace DecisionDriven.Analyzers.Tests.Rules;

/// <summary>
/// DD0025: an act that can change something or fail says how it ended.
/// </summary>
public sealed class UnstatedOutcomeTests
{
    private const string Result =
        "namespace Consumer.Results { public interface IOutcome { } public class Result<T> : IOutcome { public T? Value { get; init; } } "
        + "public sealed class Placed : Result<int> { } public sealed class Outcome { } }";

    private const string Generic = "typeof(Consumer.Results.Result<>)";

    [Fact]
    public void The_message_is_exactly_this()
    {
        // DiagnosticMessages.ExactMessageTested.
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class PlaceOrder { public int Handle(int quantity) { if (quantity > 9) { throw new System.InvalidOperationException(); } return quantity; } }"));

        Assert.Equal("DD0025", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(
            "'Consumer.Orders.PlaceOrder.Handle' throws 'InvalidOperationException' and returns 'int', "
            + "which does not say how the act ended. "
            + "Decide: return 'Consumer.Results.Result<T>', saying whether it succeeded, was refused or failed "
            + "| mark it [DesignDecision(typeof(<Set>.<Key>), Scope = ExceptionScope.<Scope>)] "
            + "citing the accepted decision that says so. "
            + "Do not add the attribute without a decision that answers this; if the reason is only that "
            + "the code already looked like this, take the design change.",
            diagnostic.GetMessage());
    }

    [Fact]
    public void The_finding_is_at_the_method_name()
    {
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class PlaceOrder { public int Handle() => throw new System.InvalidOperationException(); }"));

        Assert.Equal("Handle", diagnostic.Location.SourceTree!.GetText(TestContext.Current.CancellationToken).ToString(diagnostic.Location.SourceSpan));
    }

    [Theory]
    [InlineData("public void Handle() { throw new System.InvalidOperationException(); }", "throws 'InvalidOperationException' and returns void")]
    [InlineData("public System.Threading.Tasks.Task Handle() { throw new System.TimeoutException(); }", "throws 'TimeoutException' and returns Task")]
    [InlineData("public async System.Threading.Tasks.Task<int> Handle() { await System.Threading.Tasks.Task.Yield(); throw new System.TimeoutException(); }", "throws 'TimeoutException' and returns 'System.Threading.Tasks.Task<int>'")]
    [InlineData("public int Handle(int? quantity) => quantity ?? throw new System.InvalidOperationException();", "throws 'InvalidOperationException' and returns 'int'")]
    [InlineData("public bool Handle() { Check(); return true; } private static void Check() { throw new System.InvalidOperationException(); }", "throws 'InvalidOperationException', in 'Check' and returns 'bool'")]
    public void An_act_that_throws_is_reported(string method, string expected)
    {
        Diagnostic diagnostic = Assert.Single(Run("public sealed class PlaceOrder { " + method + " }"));

        Assert.Contains(expected, diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("private int count; public bool Handle() { count++; return true; }", "writes 'count' on its own instance and returns 'bool'")]
    [InlineData("private readonly System.Collections.Generic.List<int> lines = new(); public int Handle() { lines.Add(1); return lines.Count; }", "calls 'lines.Add' on its own instance and returns 'int'")]
    [InlineData("private int count; public int Handle() { Bump(); return count; } private void Bump() { count++; }", "writes 'count' on its own instance, in 'Bump' and returns 'int'")]
    [InlineData("public bool Handle(Order order) { order.Total = 1; return true; }", "writes 'Total' through its parameter 'order' and returns 'bool'")]
    public void An_act_that_writes_and_returns_a_bare_value_is_reported(string members, string expected)
    {
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class Order { public int Total { get; set; } } public sealed class PlaceOrder { " + members + " }"));

        Assert.Contains(expected, diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Consumer.Results.Result<int>")]
    [InlineData("System.Threading.Tasks.Task<Consumer.Results.Result<int>>")]
    [InlineData("System.Threading.Tasks.ValueTask<Consumer.Results.Result<int>>")]
    [InlineData("Consumer.Results.Placed")]
    public void An_act_that_returns_a_declared_result_is_not_reported(string returned)
    {
        Assert.Empty(Run(
            "public sealed class PlaceOrder { private int count; public " + returned + " Handle() { count++; throw new System.InvalidOperationException(); } }"));
    }

    [Fact]
    public void A_type_that_implements_a_declared_interface_is_a_result()
    {
        Assert.Empty(Run(
            "public sealed class PlaceOrder { private int count; public Consumer.Results.Placed Handle() { count++; return new Consumer.Results.Placed(); } }",
            "typeof(Consumer.Results.IOutcome)"));
    }

    [Fact]
    public void Every_declared_result_is_named_in_the_design_change()
    {
        Diagnostic diagnostic = Assert.Single(RuleHarness.Run(
            new UnstatedOutcomeAnalyzer(),
            ContractSource.File(
                Result + " namespace Consumer.Orders { public sealed class PlaceOrder { public int Handle() => throw new System.InvalidOperationException(); } }",
                Acts("Consumer.Orders") + ActResult(Generic) + ActResult("typeof(Consumer.Results.Outcome)")),
            assemblyName: "Consumer"));

        Assert.Contains(
            "return 'Consumer.Results.Result<T>' or 'Consumer.Results.Outcome', saying",
            diagnostic.GetMessage(),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("public int Handle(string name) { if (name.Length == 0) { throw new System.ArgumentException(\"empty\", nameof(name)); } return name.Length; }")]
    [InlineData("public int Handle(string? name) { if (name is null) { throw new System.ArgumentNullException(nameof(name)); } return name.Length; }")]
    [InlineData("public int Handle(int kind) => kind switch { 1 => 1, _ => throw new System.Diagnostics.UnreachableException() };")]
    [InlineData("public int Handle() => throw new System.NotImplementedException();")]
    [InlineData("public int Handle() => throw new System.NotSupportedException();")]
    [InlineData("public int Handle() { try { return 1; } catch (System.Exception) { throw; } }")]
    public void A_throw_that_is_not_an_outcome_is_not_reported(string method)
    {
        Assert.Empty(Run("public sealed class PlaceOrder { " + method + " }"));
    }

    [Fact]
    public void A_private_method_that_calls_itself_is_followed_once()
    {
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class PlaceOrder { public int Handle() { Step(3); return 1; } "
            + "private void Step(int left) { if (left > 0) { Step(left - 1); } else { throw new System.InvalidOperationException(); } } }"));

        Assert.Contains("throws 'InvalidOperationException', in 'Step'", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_method_that_calls_itself_and_its_helpers_from_many_places_is_summarised_in_bounded_space()
    {
        // A recursive-descent shape: a method that calls itself from forty places, and a chain of
        // helpers each calling the next twice. Carried up once per path this is 2^40 throws.
        System.Text.StringBuilder source = new System.Text.StringBuilder(
            "public sealed class PlaceOrder { public int Handle() { Walk(3); H0(); return 1; } private void Walk(int left) { ");

        for (int i = 0; i < 40; i++)
        {
            source.Append("if (left == ").Append(i).Append(") { Walk(left - 1); } ");
        }

        source.Append("throw new System.InvalidOperationException(); } ");

        for (int i = 0; i < 40; i++)
        {
            source.Append("private void H").Append(i).Append("() { H").Append(i + 1).Append("(); H").Append(i + 1).Append("(); } ");
        }

        source.Append("private void H40() { throw new System.TimeoutException(); } }");

        // One finding for the act, at its first throw.
        Diagnostic diagnostic = Assert.Single(Run(source.ToString()));

        Assert.Contains("throws 'InvalidOperationException', in 'Walk'", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_read_is_not_reported()
    {
        Assert.Empty(Run(
            "public sealed class ReadOrder { private readonly int total = 1; public int Handle(int extra) { int sum = total + extra; return sum; } }"));
    }

    [Fact]
    public void An_act_that_writes_and_returns_nothing_is_left_to_DD0024()
    {
        // Acts.ActStatesItsOutcome: one finding per fault, and that one is DD0024's.
        Assert.Empty(Run(
            "public sealed class PlaceOrder { private int count; public void Handle() { count++; } public int Read() => count; }"));
    }

    [Fact]
    public void A_private_method_is_not_an_act()
    {
        Assert.Empty(Run(
            "public sealed class PlaceOrder { private static int Check() => throw new System.InvalidOperationException(); }"));
    }

    [Fact]
    public void A_cited_decision_on_the_method_or_the_type_excuses_it()
    {
        const string Attribute =
            "[global::DecisionDriven.DesignDecision(typeof(object), Scope = global::DecisionDriven.ExceptionScope.Boundary)] ";

        Assert.Empty(Run(
            "public sealed class PlaceOrder { " + Attribute + "public int Handle() => throw new System.InvalidOperationException(); }"));
        Assert.Empty(Run(
            Attribute + "public sealed class PlaceOrder { public int Handle() => throw new System.InvalidOperationException(); }"));
    }

    [Fact]
    public void A_call_to_a_member_named_as_writing_is_a_write()
    {
        // Acts.WritesAreClassifiedOnce: one classification, read by every act rule.
        Diagnostic diagnostic = Assert.Single(RuleHarness.Run(
            new UnstatedOutcomeAnalyzer(),
            ContractSource.File(
                Result + " namespace Consumer.Orders { public interface IStore { void Save(object item); } "
                + "public sealed class PlaceOrder { private readonly IStore store; public PlaceOrder(IStore store) { this.store = store; } "
                + "public bool Handle(string order) { store.Save(order); return true; } } }",
                Acts("Consumer.Orders") + ActResult(Generic)),
            assemblyName: "Consumer",
            editorConfig: new System.Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.ArchWritingMembers"] = "Consumer.Orders.IStore.Save",
            }));

        Assert.Contains("calls 'IStore.Save' and returns 'bool'", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void An_assembly_that_declares_no_result_is_not_checked()
    {
        // Acts.ActStatesItsOutcome: silent, because there is no declared type to return.
        Assert.Empty(RuleHarness.Run(
            new UnstatedOutcomeAnalyzer(),
            ContractSource.File(
                "namespace Consumer.Orders { public sealed class PlaceOrder { public int Handle() => throw new System.InvalidOperationException(); } }",
                Acts("Consumer.Orders")),
            assemblyName: "Consumer"));
    }

    [Fact]
    public void An_assembly_that_declares_no_acts_has_none()
    {
        Assert.Empty(RuleHarness.Run(
            new UnstatedOutcomeAnalyzer(),
            ContractSource.File(
                Result + " namespace Consumer.Orders { public sealed class PlaceOrder { public int Handle() => throw new System.InvalidOperationException(); } }",
                ActResult(Generic)),
            assemblyName: "Consumer"));
    }

    [Fact]
    public void A_type_outside_the_declared_namespace_is_not_checked()
    {
        Assert.Empty(RuleHarness.Run(
            new UnstatedOutcomeAnalyzer(),
            ContractSource.File(
                Result + " namespace Consumer.Elsewhere { public sealed class Other { public int Handle() => throw new System.InvalidOperationException(); } }"
                + " namespace Consumer.Orders { public sealed class PlaceOrder { } }",
                Acts("Consumer.Orders") + ActResult(Generic)),
            assemblyName: "Consumer"));
    }

    private static string Acts(string prefix) =>
        "[assembly: global::DecisionDriven.Acts(\"" + prefix + "\", " + ContractSource.Decision + ")]";

    private static string ActResult(string type) =>
        "[assembly: global::DecisionDriven.ActResult(" + type + ", " + ContractSource.Decision + ")]";

    private static ImmutableArray<Diagnostic> Run(string members, string result = Generic) =>
        RuleHarness.Run(
                new UnstatedOutcomeAnalyzer(),
                ContractSource.File(
                    Result + " namespace Consumer.Orders { " + members + " }",
                    Acts("Consumer.Orders") + ActResult(result)),
                assemblyName: "Consumer")
            .OrderBy(d => d.Location.SourceSpan.Start)
            .ToImmutableArray();
}
