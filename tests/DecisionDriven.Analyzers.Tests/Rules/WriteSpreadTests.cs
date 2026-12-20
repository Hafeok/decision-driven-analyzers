using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using DecisionDriven.Analyzers.Rules;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using Xunit;

namespace DecisionDriven.Analyzers.Tests.Rules;

/// <summary>
/// DD0026: an act writes one thing.
/// </summary>
public sealed class WriteSpreadTests
{
    private const string Types =
        "public sealed class Order { public int Total { get; set; } } "
        + "public sealed class Invoice { public int Sum { get; set; } } "
        + "public sealed class Stock { } "
        + "public sealed class Tx : System.IDisposable { public void Commit() { } public void Dispose() { } } "
        + "public interface IStore { void Save(object item); Tx Begin(); int Count(); } "
        + "public sealed class SqlStore : IStore { public void Save(object item) { } public Tx Begin() => new Tx(); public int Count() => 0; } "
        + "public interface IBus { void Publish(object message); void Flush(); } ";

    private const string Fields = "private readonly IStore store; public CloseOrder(IStore store) { this.store = store; } ";

    private const string Save = "Consumer.Orders.IStore.Save";

    private const string Begin = "Consumer.Orders.IStore.Begin";

    [Fact]
    public void The_message_is_exactly_this()
    {
        // DiagnosticMessages.ExactMessageTested.
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class CloseOrder { " + Fields
            + "public void Handle(Order order, Invoice invoice) { store.Save(order); store.Save(invoice); } }"));

        Assert.Equal("DD0026", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal("store.Save(invoice)", Text(diagnostic));
        Assert.Equal(
            "'Consumer.Orders.CloseOrder.Handle' writes 'Order' and 'Invoice'. "
            + "Decide: give each thing its own act, or write them inside one transaction on one store "
            + "| mark it [DesignDecision(typeof(<Set>.<Key>), Scope = ExceptionScope.<Scope>)] "
            + "citing the accepted decision that says so. "
            + "Do not add the attribute without a decision that answers this; if the reason is only that "
            + "the code already looked like this, take the design change.",
            diagnostic.GetMessage());
    }

    [Fact]
    public void Every_thing_written_is_named_and_the_act_is_reported_once()
    {
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class CloseOrder { " + Fields
            + "public void Handle(Order order, Invoice invoice, Stock stock) { store.Save(order); store.Save(invoice); store.Save(stock); store.Save(order); } }"));

        Assert.StartsWith("'Consumer.Orders.CloseOrder.Handle' writes 'Order', 'Invoice' and 'Stock'. ", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("order.Total = 1; invoice.Sum = 2;", "writes 'Order' and 'Invoice'")]
    [InlineData("count++; store.Save(order);", "writes 'CloseOrder' and 'Order'")]
    [InlineData("order.Total = 1; store.Save(invoice);", "writes 'Order' and 'Invoice'")]
    [InlineData("store.Save(order); Persist(invoice);", "writes 'Order' and 'Invoice'")]
    public void Two_things_are_reported_however_they_are_written(string body, string expected)
    {
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class CloseOrder { private int count; " + Fields
            + "public int Handle(Order order, Invoice invoice) { " + body + " return count; } "
            + "private void Persist(Invoice invoice) { store.Save(invoice); } }"));

        Assert.Contains(expected, diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("basket.Order.Total = 1; basket.Invoice.Sum = 2; basket.Count = 3;")]
    [InlineData("basket.Lines.Add(1); basket.Order.Total = 1;")]
    public void What_was_handed_in_is_one_thing_however_deep_the_write_lands(string body)
    {
        // Acts.ActWritesOneThing: a response and its headers are both the context that holds them.
        Assert.Empty(Run(
            "public sealed class Basket { public Order Order { get; } = new(); public Invoice Invoice { get; } = new(); "
            + "public int Count { get; set; } public System.Collections.Generic.List<int> Lines { get; } = new(); } "
            + "public sealed class CloseOrder { public void Handle(Basket basket) { " + body + " } }"));
    }

    [Theory]
    [InlineData("count++; seen.Add(1); names[\"a\"] = 1;")]
    [InlineData("seen.Clear(); count = 0;")]
    public void Counters_and_framework_collections_in_fields_are_the_instance(string body)
    {
        Assert.Empty(Run(
            "public sealed class CloseOrder { private int count; "
            + "private readonly System.Collections.Generic.List<int> seen = new(); "
            + "private readonly System.Collections.Generic.Dictionary<string, int> names = new(); "
            + "public int Handle() { " + body + " return count; } }"));
    }

    [Fact]
    public void Two_written_types_held_in_fields_are_two_things()
    {
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class CloseOrder { private readonly Order order = new(); private readonly Invoice invoice = new(); "
            + "public int Handle() { order.Total = 1; invoice.Sum = 2; return 1; } }"));

        Assert.Contains("writes 'Order' and 'Invoice'", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("store.Save(order); store.Save(order);")]
    [InlineData("order.Total = 1; store.Save(order);")]
    [InlineData("var copy = new Invoice(); copy.Sum = 1; store.Save(order);")]
    [InlineData("int n = store.Count(); store.Save(order);")]
    public void One_thing_is_not_reported(string body)
    {
        Assert.Empty(Run(
            "public sealed class CloseOrder { " + Fields
            + "public void Handle(Order order, Invoice invoice) { " + body + " } }"));
    }

    [Theory]
    [InlineData("using (store.Begin()) { store.Save(order); store.Save(invoice); }")]
    [InlineData("using var tx = store.Begin(); store.Save(order); store.Save(invoice); tx.Commit();")]
    [InlineData("using (new System.Transactions.TransactionScope()) { store.Save(order); store.Save(invoice); }")]
    [InlineData("using (store.Begin()) { store.Save(order); } store.Save(order);")]
    public void Writes_inside_one_transaction_are_one_thing(string body)
    {
        // Acts.ActWritesOneThing: the transaction is the scope.
        Assert.Empty(Run(
            "public sealed class CloseOrder { " + Fields
            + "public void Handle(Order order, Invoice invoice) { " + body + " } }"));
    }

    [Theory]
    [InlineData("using (store.Begin()) { store.Save(order); store.Save(invoice); } store.Save(stock);", "writes one transaction and 'Stock'")]
    [InlineData("var tx = store.Begin(); store.Save(order); store.Save(invoice); tx.Commit(); store.Save(stock);", "writes one transaction and 'Stock'")]
    [InlineData("using (store.Begin()) { store.Save(order); } store.Save(invoice);", "writes 'Order' and 'Invoice'")]
    [InlineData("using (store.Begin()) { All(order, invoice); } store.Save(stock);", "writes one transaction and 'Stock'")]
    public void A_write_outside_the_transaction_is_a_second_thing(string body, string expected)
    {
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class CloseOrder { " + Fields
            + "public void Handle(Order order, Invoice invoice, Stock stock) { " + body + " } "
            + "private void All(Order order, Invoice invoice) { store.Save(order); store.Save(invoice); } }"));

        Assert.Contains(expected, diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_type_whose_acts_write_different_things_is_reported_once_on_the_type()
    {
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class OrderService { private readonly IStore store; public OrderService(IStore store) { this.store = store; } "
            + "public void Place(Order order) { store.Save(order); } "
            + "public void Bill(Invoice invoice) { store.Save(invoice); } "
            + "public void Replace(Order order) { store.Save(order); } }"));

        Assert.Equal("OrderService", Text(diagnostic));
        Assert.Equal(
            "'Consumer.Orders.OrderService' has acts that write 'Order' in 'Place' and 'Invoice' in 'Bill'. "
            + "Decide: give each thing its own type, so that one type changes for one thing "
            + "| mark it [DesignDecision(typeof(<Set>.<Key>), Scope = ExceptionScope.<Scope>)] "
            + "citing the accepted decision that says so. "
            + "Do not add the attribute without a decision that answers this; if the reason is only that "
            + "the code already looked like this, take the design change.",
            diagnostic.GetMessage());
    }

    [Fact]
    public void A_type_with_a_reported_act_is_not_reported_again()
    {
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class CloseOrder { " + Fields
            + "public void Handle(Order order, Invoice invoice) { store.Save(order); store.Save(invoice); } "
            + "public void Count(Stock stock) { store.Save(stock); } }"));

        Assert.Contains("'Consumer.Orders.CloseOrder.Handle' writes", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_member_named_on_an_interface_is_a_write_on_what_implements_it()
    {
        Assert.Single(Run(
            "public sealed class CloseOrder { private readonly SqlStore store = new SqlStore(); "
            + "public void Handle(Order order, Invoice invoice) { store.Save(order); store.Save(invoice); } }"));
    }

    [Fact]
    public void Every_member_of_a_type_can_be_named_at_once()
    {
        Assert.Single(Run(
            "public sealed class Announce { private readonly IBus bus; public Announce(IBus bus) { this.bus = bus; } "
            + "public void Handle(Order order, Invoice invoice) { bus.Publish(order); bus.Publish(invoice); } }",
            writing: "Consumer.Orders.IBus.*"));
    }

    [Fact]
    public void A_call_that_is_not_named_is_not_a_write()
    {
        // Acts.WritesAreClassifiedOnce: unknown, and not counted as a thing.
        Assert.Empty(Run(
            "public sealed class CloseOrder { " + Fields
            + "public void Handle(Order order, Invoice invoice) { store.Save(order); store.Save(invoice); } }",
            writing: null));
    }

    [Theory]
    [InlineData("", "[global::DecisionDriven.DesignDecision(typeof(object), Scope = global::DecisionDriven.ExceptionScope.Boundary)] ")]
    [InlineData("[global::DecisionDriven.DesignDecision(typeof(object), Scope = global::DecisionDriven.ExceptionScope.Boundary)] ", "")]
    public void A_cited_decision_on_the_method_or_the_type_excuses_it(string onType, string onMethod)
    {
        Assert.Empty(Run(
            onType + "public sealed class CloseOrder { " + Fields
            + onMethod + "public void Handle(Order order, Invoice invoice) { store.Save(order); store.Save(invoice); } }"));
    }

    [Fact]
    public void An_assembly_that_declares_no_acts_has_none()
    {
        Assert.Empty(RuleHarness.Run(
            new WriteSpreadAnalyzer(),
            ContractSource.File(
                "namespace Consumer.Orders { " + Types + "public sealed class CloseOrder { " + Fields
                + "public void Handle(Order order, Invoice invoice) { store.Save(order); store.Save(invoice); } } }"),
            assemblyName: "Consumer",
            editorConfig: Properties(Save)));
    }

    // ArchWritingMembers as an MSBuild user writes it, read the way a build reads it: through the
    // analyzer config file, whose parser reads everything after a ';' as a comment.
    [Fact]
    public async Task Every_member_in_a_list_read_from_an_analyzer_config_file_is_a_write()
    {
        await RuleHarness.VerifyThroughAnalyzerConfigAsync<WriteSpreadAnalyzer>(
            ContractSource.File(
                "namespace Consumer.Orders { " + Types
                + "public sealed class Announce { private readonly IStore store; private readonly IBus bus; "
                + "public Announce(IStore store, IBus bus) { this.store = store; this.bus = bus; } "
                + "public void Handle(Order order, Invoice invoice) { using (store.Begin()) { store.Save(order); store.Save(invoice); } {|#0:bus.Publish(order)|}; } } }",
                Acts("Consumer.Orders")),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ArchWritingMembers"] = Save + ";Consumer.Orders.IBus.Publish",
                ["ArchTransactionStarts"] = "Consumer.Other.Begin;" + Begin,
            },
            Array.Empty<RuleHarness.Referenced>(),
            new DiagnosticResult("DD0026", DiagnosticSeverity.Warning)
                .WithLocation(0)
                .WithMessage(
                    "'Consumer.Orders.Announce.Handle' writes one transaction and 'Order'. "
                    + "Decide: give each thing its own act, or write them inside one transaction on one store "
                    + "| mark it [DesignDecision(typeof(<Set>.<Key>), Scope = ExceptionScope.<Scope>)] "
                    + "citing the accepted decision that says so. "
                    + "Do not add the attribute without a decision that answers this; if the reason is only that "
                    + "the code already looked like this, take the design change."));
    }

    private static string Text(Diagnostic diagnostic) =>
        diagnostic.Location.SourceTree!.GetText(TestContext.Current.CancellationToken).ToString(diagnostic.Location.SourceSpan);

    private static string Acts(string prefix) =>
        "[assembly: global::DecisionDriven.Acts(\"" + prefix + "\", " + ContractSource.Decision + ")]";

    private static Dictionary<string, string> Properties(string? writing)
    {
        Dictionary<string, string> properties = new(StringComparer.Ordinal)
        {
            ["build_property.ArchTransactionStarts"] = Begin,
        };

        if (writing is not null)
        {
            properties["build_property.ArchWritingMembers"] = writing;
        }

        return properties;
    }

    private static ImmutableArray<Diagnostic> Run(string members, string? writing = Save) =>
        RuleHarness.Run(
                new WriteSpreadAnalyzer(),
                ContractSource.File("namespace Consumer.Orders { " + Types + members + " }", Acts("Consumer.Orders")),
                assemblyName: "Consumer",
                editorConfig: Properties(writing))
            .OrderBy(d => d.Location.SourceSpan.Start)
            .ToImmutableArray();
}
