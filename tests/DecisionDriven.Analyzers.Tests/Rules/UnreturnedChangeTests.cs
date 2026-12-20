using System;
using System.Collections.Immutable;
using System.Linq;
using DecisionDriven.Analyzers.Rules;
using Microsoft.CodeAnalysis;
using Xunit;

namespace DecisionDriven.Analyzers.Tests.Rules;

/// <summary>
/// DD0024: what an act changed is in what it returns.
/// </summary>
public sealed class UnreturnedChangeTests
{
    private const string Order =
        "public sealed class Order { public int Total { get; set; } public int Count; "
        + "public System.Collections.Generic.List<int> Lines { get; } = new(); public Order? Parent { get; set; } }";

    [Fact]
    public void The_message_is_exactly_this()
    {
        // DiagnosticMessages.ExactMessageTested.
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class PlaceOrder { public int Handle(int quantity, out int total) { total = quantity; return 1; } }"));

        Assert.Equal("DD0024", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(
            "'Consumer.Orders.PlaceOrder.Handle' hands a change back through its out parameter 'total'. "
            + "Decide: return what it changed, in the result the act returns "
            + "| mark it [DesignDecision(typeof(<Set>.<Key>), Scope = ExceptionScope.<Scope>)] "
            + "citing the accepted decision that says so. "
            + "Do not add the attribute without a decision that answers this; if the reason is only that "
            + "the code already looked like this, take the design change.",
            diagnostic.GetMessage());
    }

    [Fact]
    public void A_ref_parameter_is_reported()
    {
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class PlaceOrder { public int Handle(ref int total) => total; }"));

        Assert.Contains("hands a change back through its ref parameter 'total'", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("order.Total = 1;", "writes 'Total' through its parameter 'order'")]
    [InlineData("order.Total += 1;", "writes 'Total' through its parameter 'order'")]
    [InlineData("order.Count++;", "writes 'Count' through its parameter 'order'")]
    [InlineData("order.Parent!.Total = 1;", "writes 'Total' through its parameter 'order'")]
    [InlineData("order.Lines.Add(1);", "calls 'Lines.Add' through its parameter 'order'")]
    [InlineData("order.Lines[0] = 1;", "writes 'this[]' through its parameter 'order'")]
    [InlineData("System.Threading.Interlocked.Increment(ref order.Count);", "writes 'Count' through its parameter 'order'")]
    public void A_write_through_a_parameter_is_reported(string statement, string expected)
    {
        Diagnostic diagnostic = Assert.Single(Run(
            Order + " public sealed class PlaceOrder { public int Handle(Order order) { " + statement + " return 0; } }"));

        Assert.Contains(expected, diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains(
            "return the changed value in the result the act returns, and leave the argument as it was given",
            diagnostic.GetMessage(),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("System.Collections.Generic.List<int> lines", "lines.Add(1);", "calls 'Add' through its parameter 'lines'")]
    [InlineData("System.Collections.Generic.IDictionary<int, int> totals", "totals[1] = 2;", "writes 'this[]' through its parameter 'totals'")]
    [InlineData("int[] totals", "totals[0] = 2;", "writes '[]' through its parameter 'totals'")]
    public void A_change_to_a_collection_the_caller_passed_is_reported(string parameter, string statement, string expected)
    {
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class PlaceOrder { public int Handle(" + parameter + ") { " + statement + " return 0; } }"));

        Assert.Contains(expected, diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void One_parameter_written_twice_is_reported_once_at_the_first_write()
    {
        Diagnostic diagnostic = Assert.Single(Run(
            Order + " public sealed class PlaceOrder { public int Handle(Order order) { order.Count = 1; order.Total = 2; return 0; } }"));

        Assert.Contains("writes 'Count'", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("void", "count = 1;", "writes 'count' on its own instance and returns void")]
    [InlineData("System.Threading.Tasks.Task", "count++; return System.Threading.Tasks.Task.CompletedTask;", "writes 'count' on its own instance and returns Task")]
    [InlineData("System.Threading.Tasks.ValueTask", "this.count = 2; return default;", "writes 'count' on its own instance and returns ValueTask")]
    [InlineData("void", "seen.Add(1);", "calls 'seen.Add' on its own instance and returns void")]
    public void A_write_to_the_acts_own_state_that_nothing_returns_is_reported(string returns, string body, string expected)
    {
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class PlaceOrder { private int count; private readonly System.Collections.Generic.HashSet<int> seen = new(); "
            + "public " + returns + " Handle() { " + body + " } public int Read() => count + seen.Count; }"));

        Assert.Contains(expected, diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Decide: return what it changed, in the result the act returns", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_write_made_by_a_private_method_is_its_callers()
    {
        // Acts.ActsAreDeclared: a private method is how an act is written, not an act of its own.
        ImmutableArray<Diagnostic> diagnostics = Run(
            Order + " public sealed class PlaceOrder { private int count; "
            + "public void Handle(Order order) { Apply(order); Bump(); } "
            + "private static void Apply(Order target) { Deeper(target); } "
            + "private static void Deeper(Order target) { target.Total = 1; } "
            + "private void Bump() { count++; } public int Read() => count; }");

        Assert.Equal(2, diagnostics.Length);
        Assert.Contains(diagnostics, d => d.GetMessage().Contains(
            "'Consumer.Orders.PlaceOrder.Handle' writes 'Total' through its parameter 'order', in 'Apply'", StringComparison.Ordinal));
        Assert.Contains(diagnostics, d => d.GetMessage().Contains(
            "'Consumer.Orders.PlaceOrder.Handle' writes 'count' on its own instance, in 'Bump' and returns void", StringComparison.Ordinal));
    }

    [Fact]
    public void A_private_method_that_calls_itself_is_followed_once()
    {
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class PlaceOrder { private int count; public void Handle() { Step(3); } "
            + "private void Step(int left) { if (left > 0) { count++; Step(left - 1); } } public int Read() => count; }"));

        Assert.Contains("in 'Step'", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Theory]
    // The value an act returns is built somewhere, and that is not a change to anything.
    [InlineData("public Order Handle(int total) { Order made = new Order(); made.Total = total; made.Lines.Add(1); return made; }")]
    [InlineData("public Order Handle(int total) => new Order { Total = total, Lines = { 1 } };")]
    [InlineData("public int Handle(int total) { total = total + 1; return total; }")]
    [InlineData("public int Handle(Order order) => order.Total + order.Lines.Count + (order.Lines.Contains(1) ? 1 : 0);")]
    [InlineData("public int Handle(in int total) => total;")]
    // Its own state, when it returns something: whether that something is the change is DD0025's.
    [InlineData("public int Handle() { count++; return count; }")]
    [InlineData("public System.Threading.Tasks.Task<int> Handle() { count++; return System.Threading.Tasks.Task.FromResult(count); }")]
    // A struct passed by value is a copy.
    [InlineData("public int Handle(Point point) { point.X = 1; return point.X; }")]
    // A lambda's parameter is the lambda's.
    [InlineData("public int Handle(System.Collections.Generic.IReadOnlyList<Order> orders) { System.Action<Order> touch = o => o.Total = 1; return orders.Count; }")]
    public void What_is_not_a_change_handed_back_is_not_reported(string method)
    {
        Assert.Empty(Run(
            Order + " public struct Point { public int X; } "
            + "public sealed class PlaceOrder { private int count; " + method + " public int Read() => count; }"));
    }

    [Fact]
    public void A_private_method_is_not_an_act()
    {
        Assert.Empty(Run(
            "public sealed class PlaceOrder { public int Handle() { Fill(out int total); return total; } "
            + "private static void Fill(out int total) { total = 1; } }"));
    }

    [Fact]
    public void Dispose_is_not_reported_for_releasing_what_the_instance_holds()
    {
        Assert.Empty(Run(
            "public sealed class PlaceOrder : System.IDisposable { private bool disposed; "
            + "public void Dispose() { disposed = true; } public bool Read() => disposed; }"));
    }

    [Fact]
    public void A_type_outside_the_declared_namespace_is_not_checked()
    {
        Assert.Empty(RuleHarness.Run(
            new UnreturnedChangeAnalyzer(),
            ContractSource.File(
                "namespace Consumer.Elsewhere { public sealed class Counter { private int count; public void Bump() { count++; } public int Read() => count; } }"
                + " namespace Consumer.Orders { public sealed class PlaceOrder { } }",
                Acts("Consumer.Orders")),
            assemblyName: "Consumer"));
    }

    [Fact]
    public void An_assembly_that_declares_no_acts_has_none()
    {
        // Acts.ActsAreDeclared: silent, not running and finding nothing.
        Assert.Empty(RuleHarness.Run(
            new UnreturnedChangeAnalyzer(),
            ContractSource.File(
                "namespace Consumer.Orders { public sealed class PlaceOrder { private int count; public void Handle() { count++; } public int Read() => count; } }"),
            assemblyName: "Consumer"));
    }

    [Fact]
    public void A_sub_namespace_is_included_unless_the_declaration_says_otherwise()
    {
        const string Source =
            "namespace Consumer.Orders { public sealed class PlaceOrder { } }"
            + " namespace Consumer.Orders.Lines { public sealed class AddLine { private int count; public void Handle() { count++; } public int Read() => count; } }";

        Assert.Single(RuleHarness.Run(
            new UnreturnedChangeAnalyzer(),
            ContractSource.File(Source, Acts("Consumer.Orders")),
            assemblyName: "Consumer"));

        Assert.Empty(RuleHarness.Run(
            new UnreturnedChangeAnalyzer(),
            ContractSource.File(Source, Acts("Consumer.Orders", ", IncludeSubNamespaces = false")),
            assemblyName: "Consumer"));
    }

    [Theory]
    [InlineData("", "[global::DecisionDriven.DesignDecision(typeof(object), Scope = global::DecisionDriven.ExceptionScope.Boundary)] ")]
    [InlineData("[global::DecisionDriven.DesignDecision(typeof(object), Scope = global::DecisionDriven.ExceptionScope.Boundary)] ", "")]
    public void A_cited_decision_on_the_act_or_its_type_answers_for_it(string onType, string onMethod)
    {
        Assert.Empty(Run(
            onType + "public sealed class PlaceOrder { private int count; "
            + onMethod + "public void Handle(out int total) { count++; total = count; } }"));
    }

    [Theory]
    [InlineData("public bool TryRead(int key, out int total) { total = key; return key > 0; }")]
    [InlineData("public bool Find(int key, out int total, out string name) { total = key; name = string.Empty; return true; }")]
    [InlineData("public static bool TryRead(int key, out int total) { total = key; return key > 0; }")]
    public void A_bool_with_out_parameters_returns_both_and_is_not_reported(string method)
    {
        // Acts.ActReturnsWhatItChanged: found-or-not and the value are one result.
        Assert.Empty(Run("public sealed class ReadOrder { " + method + " }"));
    }

    [Theory]
    [InlineData("public bool Handle(ref int total) { total++; return true; }", "ref parameter 'total'")]
    [InlineData("public bool Handle(ref int total, out int other) { total++; other = 1; return true; }", "ref parameter 'total'")]
    [InlineData("public bool Handle(Order order, out int total) { order.Total = 1; total = 1; return true; }", "writes 'Total' through its parameter 'order'")]
    public void A_bool_does_not_excuse_a_ref_parameter_or_a_write_through_an_argument(string method, string expected)
    {
        Assert.Contains(
            Run(Order + "public sealed class PlaceOrder { " + method + " }"),
            diagnostic => diagnostic.GetMessage().Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void A_nested_type_is_its_outer_types_mechanism_and_has_no_acts()
    {
        // Acts.ActsAreDeclared.
        Assert.Empty(Run(
            "public sealed class PlaceOrder { public int Handle() => new Buffer().Count; "
            + "internal sealed class Buffer { private int used; internal int Count => used; internal void Reset() { used = 0; } } }"));
    }

    [Fact]
    public void An_interface_in_an_act_namespace_is_checked_by_its_signature()
    {
        Diagnostic diagnostic = Assert.Single(Run(
            "public interface IPlaceOrder { int Handle(out int total); }"));

        Assert.Contains("'Consumer.Orders.IPlaceOrder.Handle' hands a change back", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    private static string Acts(string prefix, string named = "") =>
        "[assembly: global::DecisionDriven.Acts(\"" + prefix + "\", " + ContractSource.Decision + named + ")]";

    private static ImmutableArray<Diagnostic> Run(string members) =>
        RuleHarness.Run(
                new UnreturnedChangeAnalyzer(),
                ContractSource.File("namespace Consumer.Orders { " + members + " }", Acts("Consumer.Orders")),
                assemblyName: "Consumer")
            .OrderBy(d => d.Location.SourceSpan.Start)
            .ToImmutableArray();
}
