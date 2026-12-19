using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using DecisionDriven.Analyzers.Rules;
using Microsoft.CodeAnalysis;
using Xunit;

namespace DecisionDriven.Analyzers.Tests.Rules;

/// <summary>
/// DD0028: a transaction reaches one store.
/// </summary>
public sealed class TransactionReachTests
{
    private const string Types =
        "public sealed class Order { } public sealed class Placed { } "
        + "public sealed class Tx : System.IDisposable { public void Commit() { } public void Dispose() { } } "
        + "public interface IStore { void Save(object item); Tx Begin(); } "
        + "public sealed class Table { public void Add(object row) { } } "
        + "public sealed class Db : IStore { public Table Orders { get; } = new Table(); public Table Outbox { get; } = new Table(); public void Save(object item) { } public Tx Begin() => new Tx(); } "
        + "public interface IBus { void Publish(object message); } "
        + "public interface IArchive { void Save(object item); } ";

    private const string Fields =
        "private readonly IStore store; private readonly IBus bus; private readonly IArchive archive; private readonly Db db = new Db(); private int count; "
        + "public PlaceOrder(IStore store, IBus bus, IArchive archive) { this.store = store; this.bus = bus; this.archive = archive; } "
        + "public int Read() => count; ";

    [Fact]
    public void The_message_is_exactly_this()
    {
        // DiagnosticMessages.ExactMessageTested.
        Diagnostic diagnostic = Assert.Single(Run(
            "using (store.Begin()) { store.Save(order); bus.Publish(new Placed()); }"));

        Assert.Equal("DD0028", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal("bus.Publish(new Placed())", Text(diagnostic));
        Assert.Equal(
            "'Consumer.Orders.PlaceOrder.Handle' calls 'IBus.Publish' on 'IBus' inside a transaction on 'IStore', which cannot revert it. "
            + "Decide: write an outbox row in the same transaction and send it afterwards, or make it a compensating act of its own "
            + "| mark it [DesignDecision(typeof(<Set>.<Key>), Scope = ExceptionScope.<Scope>)] "
            + "citing the accepted decision that says so. "
            + "Do not add the attribute without a decision that answers this; if the reason is only that "
            + "the code already looked like this, take the design change.",
            diagnostic.GetMessage());
    }

    [Theory]
    [InlineData("using var tx = store.Begin(); store.Save(order); archive.Save(order); tx.Commit();", "calls 'IArchive.Save' on 'IArchive' inside a transaction on 'IStore'")]
    [InlineData("using (db.Begin()) { db.Orders.Add(order); bus.Publish(new Placed()); }", "calls 'IBus.Publish' on 'IBus' inside a transaction on 'Db'")]
    [InlineData("using (store.Begin()) { store.Save(order); Tell(); }", "calls 'IBus.Publish', in 'Tell' on 'IBus' inside a transaction on 'IStore'")]
    // An ambient transaction: its store is the first one written inside it.
    [InlineData("using (new System.Transactions.TransactionScope()) { store.Save(order); bus.Publish(new Placed()); }", "on 'IBus' inside a transaction on 'IStore'")]
    public void A_write_to_another_store_inside_the_transaction_is_reported(string body, string expected)
    {
        Diagnostic diagnostic = Assert.Single(Run(body));

        Assert.Contains(expected, diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_such_write_is_reported()
    {
        Assert.Equal(2, Run("using (store.Begin()) { bus.Publish(new Placed()); archive.Save(order); store.Save(order); }").Length);
    }

    [Theory]
    // The outbox: the message is a row in the same store, in the same transaction.
    [InlineData("using (db.Begin()) { db.Orders.Add(order); db.Outbox.Add(new Placed()); }")]
    // Published after the commit.
    [InlineData("var tx = store.Begin(); store.Save(order); tx.Commit(); bus.Publish(new Placed());")]
    [InlineData("using (store.Begin()) { store.Save(order); } bus.Publish(new Placed());")]
    // A type and an interface it implements are one store.
    [InlineData("using (store.Begin()) { db.Save(order); }")]
    // The method's own memory was never going to be reverted.
    [InlineData("using (store.Begin()) { store.Save(order); count++; }")]
    // No transaction at all is DD0026's question, not this one's.
    [InlineData("store.Save(order); bus.Publish(new Placed());")]
    public void What_the_transaction_can_revert_is_not_reported(string body)
    {
        Assert.Empty(Run(body));
    }

    [Theory]
    [InlineData("", "[global::DecisionDriven.DesignDecision(typeof(object), Scope = global::DecisionDriven.ExceptionScope.Boundary)] ")]
    [InlineData("[global::DecisionDriven.DesignDecision(typeof(object), Scope = global::DecisionDriven.ExceptionScope.Boundary)] ", "")]
    public void A_cited_decision_on_the_method_or_the_type_excuses_it(string onType, string onMethod)
    {
        Assert.Empty(Run("using (store.Begin()) { store.Save(order); bus.Publish(new Placed()); }", onType, onMethod));
    }

    [Fact]
    public void An_assembly_that_declares_no_acts_has_none()
    {
        Assert.Empty(Run("using (store.Begin()) { store.Save(order); bus.Publish(new Placed()); }", acts: false));
    }

    private static string Text(Diagnostic diagnostic) =>
        diagnostic.Location.SourceTree!.GetText(TestContext.Current.CancellationToken).ToString(diagnostic.Location.SourceSpan);

    private static ImmutableArray<Diagnostic> Run(string body, string onType = "", string onMethod = "", bool acts = true) =>
        RuleHarness.Run(
                new TransactionReachAnalyzer(),
                ContractSource.File(
                    "namespace Consumer.Orders { " + Types + onType + "public sealed class PlaceOrder { " + Fields
                    + onMethod + "public void Handle(Order order) { " + body + " } "
                    + "private void Tell() { bus.Publish(new Placed()); } } }",
                    acts ? "[assembly: global::DecisionDriven.Acts(\"Consumer.Orders\", " + ContractSource.Decision + ")]" : string.Empty),
                assemblyName: "Consumer",
                editorConfig: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["build_property.ArchWritingMembers"] =
                        "Consumer.Orders.IStore.Save,Consumer.Orders.IBus.Publish,Consumer.Orders.IArchive.Save,Consumer.Orders.Table.Add",
                    ["build_property.ArchTransactionStarts"] = "Consumer.Orders.IStore.Begin",
                })
            .OrderBy(d => d.Location.SourceSpan.Start)
            .ToImmutableArray();
}
