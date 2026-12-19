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
/// DD0027: a cross-cutting concern is not carried inside an act that writes a thing.
/// </summary>
public sealed class InlineConcernTests
{
    private const string Types =
        "public sealed class Order { public int Total { get; set; } } "
        + "public interface IStore { void Save(object item); int Count(); } "
        + "public interface ILog { void Write(string text); } "
        + "public static class LogExtensions { public static void Info(this ILog log, string text) => log.Write(text); } "
        + "public sealed class Retry { public void Run(System.Action action) => action(); } "
        + "public interface IPlaceOrder { void Handle(Order order); } ";

    private const string Fields =
        "private readonly IStore store; private readonly ILog log; private readonly Retry retry = new Retry(); "
        + "public PlaceOrder(IStore store, ILog log) { this.store = store; this.log = log; } ";

    private const string Guard =
        "| mark it [DesignDecision(typeof(<Set>.<Key>), Scope = ExceptionScope.<Scope>)] "
        + "citing the accepted decision that says so. "
        + "Do not add the attribute without a decision that answers this; if the reason is only that "
        + "the code already looked like this, take the design change.";

    [Fact]
    public void The_message_is_exactly_this()
    {
        // DiagnosticMessages.ExactMessageTested.
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class PlaceOrder { " + Fields
            + "public void Handle(Order order) { log.Write(\"placing\"); store.Save(order); } }"));

        Assert.Equal("DD0027", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal("log.Write(\"placing\")", Text(diagnostic));
        Assert.Equal(
            "'Consumer.Orders.PlaceOrder.Handle' writes 'Order' and carries observability inline: it calls 'ILog.Write'. "
            + "Decide: move it to a type that wraps this act and takes the act's own interface, so the act does one thing "
            + Guard,
            diagnostic.GetMessage());
    }

    [Theory]
    [InlineData("log.Info(\"placing\"); store.Save(order);", "carries observability inline: it calls 'ILog.Info'")]
    [InlineData("store.Save(order); Tell();", "carries observability inline: it calls 'ILog.Write', in 'Tell'")]
    [InlineData("order.Total = 1; log.Write(\"x\");", "writes 'Order' and carries observability inline")]
    [InlineData("retry.Run(() => store.Save(order));", "carries tolerance for success inline: it calls 'Retry.Run'")]
    [InlineData("for (int i = 0; i < 3; i++) { try { store.Save(order); return; } catch (System.TimeoutException) { } }", "carries tolerance for success inline: it retries 'IStore.Save' in a loop")]
    [InlineData("while (true) { try { store.Save(order); break; } catch (System.TimeoutException) { } }", "it retries 'IStore.Save' in a loop")]
    public void A_concern_beside_a_write_is_reported(string body, string expected)
    {
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class PlaceOrder { " + Fields
            + "public void Handle(Order order) { " + body + " } private void Tell() { log.Write(\"told\"); } }"));

        Assert.Contains(expected, diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void Each_category_is_reported_once_at_its_first_site()
    {
        ImmutableArray<Diagnostic> diagnostics = Run(
            "public sealed class PlaceOrder { " + Fields
            + "public void Handle(Order order) { log.Write(\"a\"); retry.Run(() => store.Save(order)); log.Write(\"b\"); retry.Run(() => { }); } }");

        Assert.Equal(2, diagnostics.Length);
        Assert.Equal("log.Write(\"a\")", Text(diagnostics[0]));
        Assert.Contains("carries tolerance for success inline", diagnostics[1].GetMessage(), StringComparison.Ordinal);
    }

    [Theory]
    // A read that logs has no write to protect.
    [InlineData("log.Write(\"counting\"); int n = store.Count();")]
    // Acts.ValidationIsTheActsRefusal: reading and refusing is the act's own.
    [InlineData("if (order.Total < 0) { return; } store.Save(order);")]
    // Turning a failure into the stated outcome is what DD0025 asks for, and is not a retry.
    [InlineData("try { store.Save(order); } catch (System.TimeoutException) { order = null!; }")]
    // A loop over writes that catches nothing retries nothing.
    [InlineData("for (int i = 0; i < 3; i++) { store.Save(order); }")]
    public void What_is_not_a_concern_is_not_reported(string body)
    {
        Assert.Empty(Run(
            "public sealed class PlaceOrder { " + Fields
            + "public void Handle(Order order) { " + body + " } }"));
    }

    [Theory]
    [InlineData("System.Diagnostics.ActivitySource", "source.StartActivity(\"place\")", "it calls 'ActivitySource.StartActivity'")]
    [InlineData("System.Diagnostics.Metrics.Counter<int>", "source.Add(1)", "it calls 'Counter.Add'")]
    public void The_framework_types_are_observability_by_default(string type, string call, string expected)
    {
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class PlaceOrder { private readonly IStore store; private readonly " + type + " source; "
            + "public PlaceOrder(IStore store, " + type + " source) { this.store = store; this.source = source; } "
            + "public void Handle(Order order) { " + call + "; store.Save(order); } }"));

        Assert.Contains(expected, diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_type_that_wraps_its_own_interface_is_where_a_concern_belongs()
    {
        Assert.Empty(Run(
            "public sealed class LoggedPlaceOrder : IPlaceOrder { private readonly IPlaceOrder inner; private readonly ILog log; private int calls; "
            + "public LoggedPlaceOrder(IPlaceOrder inner, ILog log) { this.inner = inner; this.log = log; } "
            + "public void Handle(Order order) { calls++; log.Write(\"placing\"); inner.Handle(order); } public int Calls() => calls; }"));
    }

    [Fact]
    public void A_concern_that_writes_a_thing_is_reported_with_this_message()
    {
        Diagnostic diagnostic = Assert.Single(Run(
            "public sealed class LoggedPlaceOrder : IPlaceOrder { private readonly IPlaceOrder inner; private readonly IStore store; "
            + "public LoggedPlaceOrder(IPlaceOrder inner, IStore store) { this.inner = inner; this.store = store; } "
            + "public void Handle(Order order) { inner.Handle(order); store.Save(order); } }"));

        Assert.Equal("store.Save(order)", Text(diagnostic));
        Assert.Equal(
            "'Consumer.Orders.LoggedPlaceOrder.Handle' is a concern around 'IPlaceOrder' and writes 'Order'. "
            + "Decide: leave the write to the act it wraps, or make this an act of its own "
            + Guard,
            diagnostic.GetMessage());
    }

    [Theory]
    [InlineData("", "[global::DecisionDriven.DesignDecision(typeof(object), Scope = global::DecisionDriven.ExceptionScope.Boundary)] ")]
    [InlineData("[global::DecisionDriven.DesignDecision(typeof(object), Scope = global::DecisionDriven.ExceptionScope.Boundary)] ", "")]
    public void A_cited_decision_on_the_method_or_the_type_excuses_it(string onType, string onMethod)
    {
        Assert.Empty(Run(
            onType + "public sealed class PlaceOrder { " + Fields
            + onMethod + "public void Handle(Order order) { log.Write(\"placing\"); store.Save(order); } }"));
    }

    [Fact]
    public void An_assembly_that_declares_no_acts_has_none()
    {
        Assert.Empty(RuleHarness.Run(
            new InlineConcernAnalyzer(),
            ContractSource.File(
                "namespace Consumer.Orders { " + Types + "public sealed class PlaceOrder { " + Fields
                + "public void Handle(Order order) { log.Write(\"placing\"); store.Save(order); } } }"),
            assemblyName: "Consumer",
            editorConfig: Properties()));
    }

    // The lists as an MSBuild user writes them, read the way a build reads them: through the
    // analyzer config file, whose parser reads everything after a ';' as a comment.
    [Fact]
    public async Task Every_type_in_a_list_read_from_an_analyzer_config_file_is_a_concern()
    {
        await RuleHarness.VerifyThroughAnalyzerConfigAsync<InlineConcernAnalyzer>(
            ContractSource.File(
                "namespace Consumer.Orders { " + Types + "public sealed class PlaceOrder { " + Fields
                + "public void Handle(Order order) { {|#0:log.Write(\"placing\")|}; {|#1:retry.Run(() => store.Save(order))|}; } } }",
                Acts("Consumer.Orders")),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ArchWritingMembers"] = "Consumer.Orders.IStore.Save",
                ["ArchObservabilityTypes"] = "Consumer.Other.ITrace;Consumer.Orders.ILog",
                ["ArchToleranceTypes"] = "Consumer.Other.Breaker;Consumer.Orders.Retry",
            },
            Array.Empty<RuleHarness.Referenced>(),
            new DiagnosticResult("DD0027", DiagnosticSeverity.Warning)
                .WithLocation(0)
                .WithMessage(
                    "'Consumer.Orders.PlaceOrder.Handle' writes 'Order' and carries observability inline: it calls 'ILog.Write'. "
                    + "Decide: move it to a type that wraps this act and takes the act's own interface, so the act does one thing "
                    + Guard),
            new DiagnosticResult("DD0027", DiagnosticSeverity.Warning)
                .WithLocation(1)
                .WithMessage(
                    "'Consumer.Orders.PlaceOrder.Handle' writes 'Order' and carries tolerance for success inline: it calls 'Retry.Run'. "
                    + "Decide: move it to a type that wraps this act and takes the act's own interface, so the act does one thing "
                    + Guard));
    }

    private static string Text(Diagnostic diagnostic) =>
        diagnostic.Location.SourceTree!.GetText(TestContext.Current.CancellationToken).ToString(diagnostic.Location.SourceSpan);

    private static string Acts(string prefix) =>
        "[assembly: global::DecisionDriven.Acts(\"" + prefix + "\", " + ContractSource.Decision + ")]";

    private static Dictionary<string, string> Properties() => new(StringComparer.Ordinal)
    {
        ["build_property.ArchWritingMembers"] = "Consumer.Orders.IStore.Save",
        ["build_property.ArchObservabilityTypes"] = "Consumer.Orders.ILog",
        ["build_property.ArchToleranceTypes"] = "Consumer.Orders.Retry",
    };

    private static ImmutableArray<Diagnostic> Run(string members) =>
        RuleHarness.Run(
                new InlineConcernAnalyzer(),
                ContractSource.File("namespace Consumer.Orders { " + Types + members + " }", Acts("Consumer.Orders")),
                assemblyName: "Consumer",
                editorConfig: Properties())
            .OrderBy(d => d.Location.SourceSpan.Start)
            .ToImmutableArray();
}
