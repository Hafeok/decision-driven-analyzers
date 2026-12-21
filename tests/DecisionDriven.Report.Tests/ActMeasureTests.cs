using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using DecisionDriven.Analyzers.Facts;
using DecisionDriven.Report.Facts;
using DecisionDriven.Report.Tests.Fixtures;
using Xunit;

namespace DecisionDriven.Report.Tests;

/// <summary>
/// The single responsibility measures, over assemblies compiled for real.
/// </summary>
public sealed class ActMeasureTests
{
    private const string Store =
        "namespace Fix.Store {\n"
        + "  public sealed class Order { public int Total { get; set; } }\n"
        + "  public sealed class Invoice { public int Sum { get; set; } }\n"
        + "  public interface IStore { void Save(string name); }\n"
        + "  public sealed class FileStore : IStore { public void Save(string name) => System.IO.File.WriteAllText(name, name); }\n"
        + "}\n";

    private const string Service =
        "[assembly: DecisionDriven.ActResult(typeof(Fix.Service.Outcome), typeof(object))]\n"
        + "namespace DecisionDriven {\n"
        + "  [System.AttributeUsage(System.AttributeTargets.Assembly, AllowMultiple = true)]\n"
        + "  internal sealed class ActResultAttribute : System.Attribute { public ActResultAttribute(System.Type result, System.Type decision) { } }\n"
        + "}\n"
        + "namespace Fix.Service { public sealed class Outcome { } }\n"
        + "namespace Fix.Service.Orders {\n"
        + "  using Fix.Store;\n"
        + "  public sealed class Handler {\n"
        + "    private readonly IStore store; private int handled;\n"
        + "    public Handler(IStore store) { this.store = store; handled = 0; }\n"
        + "    public void Close(Order order) { store.Save(\"o\"); order.Total = 1; handled++; }\n"
        + "    public Order Price(Order order, Invoice invoice) { order.Total = 2; invoice.Sum = 2; Note(); return order; }\n"
        + "    public int Count(Order order) { store.Save(\"c\"); return order.Total; }\n"
        + "    public bool TryPick(Order order, out int total) { total = order.Total; store.Save(\"p\"); return true; }\n"
        + "    public void Swap(ref int a) { store.Save(\"s\"); a = 1; }\n"
        + "    public int Check(string name) { store.Save(name); if (name.Length == 0) { throw new System.ArgumentException(\"n\"); } return 1; }\n"
        + "    public string Read(Order order) => order.Total.ToString();\n"
        + "    public void Trace(Order order) { order.Total = 5; System.Diagnostics.Activity.Current?.AddTag(\"k\", \"v\"); }\n"
        + "    public Fix.Service.Outcome Fail(Order order) { store.Save(\"f\"); throw new System.InvalidOperationException(); }\n"
        + "    private void Note() { if (handled < 0) { throw new System.InvalidOperationException(); } }\n"
        + "  }\n"
        + "}\n"
        + "namespace Fix.Service.Billing {\n"
        + "  using Fix.Store;\n"
        + "  public sealed class Biller {\n"
        + "    private readonly IStore store;\n"
        + "    public Biller(IStore store) { this.store = store; }\n"
        + "    public Invoice Bill(Invoice invoice) { store.Save(\"b\"); invoice.Sum = 3; return invoice; }\n"
        + "    public void Touch(Order order) { store.Save(\"t\"); order.Total = 9; }\n"
        + "  }\n"
        + "}\n";

    private const string Handler = "M:Fix.Service.Orders.Handler.";

    private static readonly string[] Listed =
    {
        Handler + "Close(Fix.Store.Order)",
        Handler + "Price(Fix.Store.Order,Fix.Store.Invoice)",
        Handler + "Count(Fix.Store.Order)",
        Handler + "TryPick(Fix.Store.Order,System.Int32@)",
        Handler + "Swap(System.Int32@)",
        Handler + "Check(System.String)",
        Handler + "Read(Fix.Store.Order)",
        Handler + "Trace(Fix.Store.Order)",
        Handler + "Fail(Fix.Store.Order)",
        "M:Fix.Service.Billing.Biller.Bill(Fix.Store.Invoice)",
        "M:Fix.Service.Billing.Biller.Touch(Fix.Store.Order)",
    };

    [Fact]
    public void Each_measure_counts_its_sites_over_the_acts_that_write()
    {
        using Scratch scratch = new Scratch();
        FactsFile facts = Write(scratch);

        // Ten of the eleven listed acts write; Read does not, and is no opportunity anywhere.
        Assert.Equal((6, 10), Of(facts, "acts.unreturned-change", "Fix.Service"));
        Assert.Equal((2, 10), Of(facts, "acts.write-spread", "Fix.Service"));
        Assert.Equal((1, 10), Of(facts, "acts.mixed-concern", "Fix.Service"));
        Assert.Equal((1, 10), Of(facts, "acts.unstated-outcome", "Fix.Service"));

        // Order and Invoice are each written from Orders and from Billing; Handler only from its own slice.
        Assert.Equal((2, 2), Of(facts, "acts.slice-scatter", "Fix.Store"));
        Assert.Equal((0, 1), Of(facts, "acts.slice-scatter", "Fix.Service"));

        // Nothing in the store's assembly was listed.
        Assert.Equal((0, 0), Of(facts, "acts.unreturned-change", "Fix.Store"));
    }

    [Fact]
    public void An_unreturned_change_says_which_kind_it_is()
    {
        using Scratch scratch = new Scratch();
        Dictionary<string, string> sites = Sites(Write(scratch), "acts.unreturned-change");

        Assert.Equal("'Fix.Service.Orders.Handler.Close' changes its own state and returns nothing", sites[Listed[0]]);
        Assert.Equal("'Fix.Service.Orders.Handler.Price' changes 'Invoice' through its parameter", sites[Listed[1]]);
        Assert.Equal("'Fix.Service.Orders.Handler.Swap' hands a change back through a by-reference parameter", sites[Listed[4]]);

        // Found-or-not and the value as one result: bool with out is not a site. Neither is a read.
        Assert.DoesNotContain(Listed[3], sites.Keys);
        Assert.DoesNotContain(Listed[2], sites.Keys);
    }

    [Fact]
    public void The_other_findings_are_exactly_these()
    {
        using Scratch scratch = new Scratch();
        FactsFile facts = Write(scratch);

        Assert.Equal(
            new[]
            {
                "'Fix.Service.Orders.Handler.Close' writes 2 things: Handler, Order",
                "'Fix.Service.Orders.Handler.Price' writes 2 things: Invoice, Order",
            },
            Sites(facts, "acts.write-spread").Values.OrderBy(f => f, StringComparer.Ordinal));

        Assert.Equal(
            "'Fix.Service.Orders.Handler.Trace' writes, and carries observability inline",
            Assert.Single(Sites(facts, "acts.mixed-concern")).Value);

        // Price throws in a private method it calls and returns an Order. Fail throws and returns the
        // declared result; Check throws only an argument exception.
        Assert.Equal(
            "'Fix.Service.Orders.Handler.Price' ends by throwing, and what it returns does not say how it ended",
            Assert.Single(Sites(facts, "acts.unstated-outcome")).Value);

        Assert.Equal(
            "'Fix.Store.Order' is written from 2 slices: Fix.Service.Billing, Fix.Service.Orders",
            Sites(facts, "acts.slice-scatter")["T:Fix.Store.Order"]);
    }

    [Fact]
    public void Without_a_list_the_proposed_acts_are_measured()
    {
        using Scratch scratch = new Scratch();
        FactsFile facts = Write(scratch, listed: false);

        // Trace and Read reach no write outside the process, and Price does not either: eight are proposed.
        Assert.Equal(8, Of(facts, "acts.write-spread", "Fix.Service").Opportunities);

        // The store's own Save is proposed too, and writes nothing it holds.
        Assert.Equal((0, 1), Of(facts, "acts.write-spread", "Fix.Store"));
    }

    [Fact]
    public void A_file_that_is_not_a_list_of_acts_is_exit_code_1()
    {
        using Scratch scratch = new Scratch();
        Write(scratch);
        scratch.Write("not-a-list.txt", "M:Something\n");

        (FactsOptions? options, _) = FactsOptions.Parse(new[] { "--assembly", scratch.PathOf("bin"), "--out", scratch.PathOf("out/f.ddfacts"), "--acts", scratch.PathOf("not-a-list.txt") });

        Assert.Equal(1, FactsCommand.Run(options!, TextWriter.Null, TextWriter.Null, CancellationToken.None));
    }

    // Closer needs two contracts that each reach a write, and a decorator of its contract logs.
    // Single needs one, and nothing records it.
    private const string Shop =
        "namespace Shop.Orders {\n"
        + "  using Fix.Store;\n"
        + "  public interface IMail { void Send(string name); }\n"
        + "  public sealed class FileMail : IMail { public void Send(string name) => System.IO.File.Delete(name); }\n"
        + "  public sealed class AuditLogger { public void Write(string line) { } }\n"
        + "  public interface IClose { void Close(string name); }\n"
        + "  public sealed class Closer : IClose {\n"
        + "    private readonly IStore store; private readonly IMail mail;\n"
        + "    public Closer(IStore store, IMail mail) { this.store = store; this.mail = mail; }\n"
        + "    public void Close(string name) { store.Save(name); mail.Send(name); }\n"
        + "  }\n"
        + "  public sealed class LoggedClose : IClose {\n"
        + "    private readonly IClose inner; private readonly AuditLogger logger;\n"
        + "    public LoggedClose(IClose inner, AuditLogger logger) { this.inner = inner; this.logger = logger; }\n"
        + "    public void Close(string name) { inner.Close(name); logger.Write(name); }\n"
        + "  }\n"
        + "  public sealed class Single {\n"
        + "    private readonly IStore store;\n"
        + "    public Single(IStore store) { this.store = store; }\n"
        + "    public int Put(string name) { store.Save(name); return 1; }\n"
        + "  }\n"
        + "}\n";

    private static readonly string[] ShopActs = { "M:Shop.Orders.Closer.Close(System.String)", "M:Shop.Orders.Single.Put(System.String)" };

    [Fact]
    public void An_act_is_observed_where_a_decorator_of_its_contract_records_it()
    {
        using Scratch scratch = new Scratch();
        FactsFile facts = WriteShop(scratch);

        Assert.Equal((1, 2), Of(facts, "acts.unobserved", "Shop"));
        Assert.Equal(
            "'Shop.Orders.Single.Put' writes, and nothing that was read records what it did",
            Sites(facts, "acts.unobserved")[ShopActs[1]]);
    }

    [Fact]
    public void The_tolerance_gap_is_the_arithmetic_on_the_defaults_and_says_so()
    {
        using Scratch scratch = new Scratch();
        Dictionary<string, string> sites = Sites(WriteShop(scratch), "acts.tolerance-gap");

        // One dependency, no retry: 0.9995 x 0.99 = 98.95%. Two: that squared, 97.91%.
        Assert.Equal(
            "'Shop.Orders.Single.Put' needs 1 dependency inline, with no retry seen: 98.95% expected against 99.90% required, on default inputs",
            sites[ShopActs[1]]);
        Assert.Equal(
            "'Shop.Orders.Closer.Close' needs 2 dependencies inline, with no retry seen: 97.91% expected against 99.90% required, on default inputs",
            sites[ShopActs[0]]);
    }

    [Fact]
    public void Declared_numbers_replace_the_defaults()
    {
        using Scratch scratch = new Scratch();

        // With no transient errors one dependency is 99.95% and two are 99.900025%: both meet 99.9%.
        Assert.Equal((0, 2), Of(WriteShop(scratch, "--transient-error", "0"), "acts.tolerance-gap", "Shop"));

        // Ask for more and the two-dependency act falls short again, on numbers that are no longer defaults.
        Assert.Equal(
            "'Shop.Orders.Closer.Close' needs 2 dependencies inline, with no retry seen: 99.90% expected against 99.95% required",
            Assert.Single(Sites(WriteShop(scratch, "--transient-error", "0", "--required-success", "0.9995"), "acts.tolerance-gap")).Value);

        (FactsOptions? options, string? error) = FactsOptions.Parse(new[] { "--assembly", "x", "--uptime", "99.95" });
        Assert.Null(options);
        Assert.Equal("--uptime needs a number from 0 to 1, and got 99.95.", error);
    }

    [Fact]
    public void A_slice_is_a_level_under_the_root_namespace_and_the_depth_is_a_setting()
    {
        using Scratch scratch = new Scratch();

        // Orders and Billing are two slices under Fix.Service. At depth 0 the assembly is one slice.
        Assert.Equal((2, 2), Of(Write(scratch), "acts.slice-scatter", "Fix.Store"));
        Assert.Equal((0, 2), Of(Write(scratch, true, "--slice-depth", "0"), "acts.slice-scatter", "Fix.Store"));
    }

    [Fact]
    public void A_logger_is_known_by_its_name_and_others_can_be_named()
    {
        using Scratch scratch = new Scratch();

        // AuditLogger is observability by its name, so the decorator carries the concern; a type
        // called anything else is, once it is named.
        Assert.Equal((0, 2), Of(WriteShop(scratch, "--observability", "Fix.Store.IStore"), "acts.unobserved", "Shop"));
    }

    private static FactsFile WriteShop(Scratch scratch, params string[] more)
    {
        string bin = scratch.PathOf("shop-bin");

        if (!Directory.Exists(bin))
        {
            string store = Build.Assembly(bin, "Fix.Store", new Dictionary<string, string> { [scratch.PathOf("Store.cs")] = Store });
            Build.Assembly(bin, "Shop", new Dictionary<string, string> { [scratch.PathOf("Shop.cs")] = Shop }, new[] { store });
            scratch.Write("shop-acts/Shop.ddacts", "ddacts 1\n" + string.Join("\n", ShopActs) + "\n");
        }

        List<string> args = new List<string>
        {
            "--assembly", bin, "--repo", scratch.Root, "--out", scratch.PathOf("out/shop.ddfacts"), "--acts", scratch.PathOf("shop-acts"),
        };
        args.AddRange(more);

        (FactsOptions? options, string? error) = FactsOptions.Parse(args);
        Assert.Null(error);
        Assert.Equal(0, FactsCommand.Run(options!, TextWriter.Null, TextWriter.Null, CancellationToken.None));

        return FactsFile.Parse(File.ReadAllText(scratch.PathOf("out/shop.ddfacts")))!;
    }

    private static (int Sites, int Opportunities) Of(FactsFile facts, string measure, string assembly)
    {
        MeasureFact fact = Assert.Single(facts.Measures, m => m.Measure == measure && m.Assembly == assembly);
        return (fact.Sites, fact.Opportunities);
    }

    private static Dictionary<string, string> Sites(FactsFile facts, string measure) =>
        facts.Sites.Where(s => s.Measure == measure).ToDictionary(s => s.Symbol, s => s.Finding, StringComparer.Ordinal);

    private static FactsFile Write(Scratch scratch, bool listed = true, params string[] more)
    {
        string bin = scratch.PathOf("bin");

        if (!Directory.Exists(bin))
        {
            string store = Build.Assembly(bin, "Fix.Store", new Dictionary<string, string> { [scratch.PathOf("Store.cs")] = Store });
            Build.Assembly(bin, "Fix.Service", new Dictionary<string, string> { [scratch.PathOf("Service.cs")] = Service }, new[] { store });
        }

        List<string> args = new List<string> { "--assembly", bin, "--repo", scratch.Root, "--out", scratch.PathOf("out/facts.ddfacts") };

        if (listed)
        {
            // A proposal, with no decision line: measuring reads it all the same.
            scratch.Write("acts/Fix.Service.ddacts", "ddacts 1\n" + string.Join("\n", Listed) + "\n");
            args.Add("--acts");
            args.Add(scratch.PathOf("acts"));
        }

        args.AddRange(more);

        (FactsOptions? options, string? error) = FactsOptions.Parse(args);
        Assert.Null(error);
        Assert.Equal(0, FactsCommand.Run(options!, TextWriter.Null, TextWriter.Null, CancellationToken.None));

        return FactsFile.Parse(File.ReadAllText(scratch.PathOf("out/facts.ddfacts")))!;
    }
}
