using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using DecisionDriven.Analyzers.Facts;
using DecisionDriven.Report.Acts;
using DecisionDriven.Report.Facts;
using DecisionDriven.Report.Tests.Fixtures;
using Xunit;

namespace DecisionDriven.Report.Tests;

/// <summary>
/// The declarations file, and what the act measures do with what it says.
/// </summary>
public sealed class DeclarationTests
{
    private const string Store =
        "namespace Fix.Store {\n"
        + "  public sealed class Order { public int Total { get; set; } }\n"
        + "  public interface IStore { void Save(string name); }\n"
        + "  public sealed class FileStore : IStore { public void Save(string name) => System.IO.File.WriteAllText(name, name); }\n"
        + "}\n";

    // Closer needs the store and the mail; Single needs the store. Both change an order, from two
    // namespaces under Shop.
    private const string Shop =
        "namespace Shop.Orders {\n"
        + "  using Fix.Store;\n"
        + "  public interface IMail { void Send(string name); }\n"
        + "  public sealed class FileMail : IMail { public void Send(string name) => System.IO.File.Delete(name); }\n"
        + "  public sealed class Closer {\n"
        + "    private readonly IStore store; private readonly IMail mail;\n"
        + "    public Closer(IStore store, IMail mail) { this.store = store; this.mail = mail; }\n"
        + "    public Order Close(Order order) { store.Save(\"c\"); mail.Send(\"c\"); order.Total = 1; return order; }\n"
        + "  }\n"
        + "}\n"
        + "namespace Shop.Billing {\n"
        + "  using Fix.Store;\n"
        + "  public sealed class Single {\n"
        + "    private readonly IStore store;\n"
        + "    public Single(IStore store) { this.store = store; }\n"
        + "    public Order Put(Order order) { store.Save(\"p\"); order.Total = 2; return order; }\n"
        + "  }\n"
        + "  public static class Flags { public static void Raise(string name) => System.AppContext.SetSwitch(name, true); }\n"
        + "}\n";

    private const string Close = "M:Shop.Orders.Closer.Close(Fix.Store.Order)";

    private const string Put = "M:Shop.Billing.Single.Put(Fix.Store.Order)";

    [Fact]
    public void A_file_is_read_line_by_line_and_a_line_it_cannot_read_is_said()
    {
        (Declarations? read, string? error) = Declarations.Parse(
            "dddecl 1\n# what this solution decided\ndecision Design.Inputs\n"
            + "store orders Fix.Store.IStore uptime 0.9999 validated retries\n"
            + "integration mail\tShop.Orders.IMail\n"
            + "slice Shop\nobserves Shop.Audit\nretries Shop.Again\nrequired-success 0.99\n");

        Assert.Null(error);
        Assert.Equal("Design.Inputs", read!.Decision);
        Assert.Equal(
            new[]
            {
                new Declarations.Dependency("store", "orders", "Fix.Store.IStore", 0.9999, true, true),
                new Declarations.Dependency("integration", "mail", "Shop.Orders.IMail", null, false, false),
            },
            read.Dependencies);
        Assert.Equal(0.99, read.RequiredSuccess);
        Assert.Equal("orders", read.For("Fix.Store.IStore")!.Name);
        Assert.Null(read.For("Fix.Store.IStoreKeeper"));

        Assert.Equal("the first line is not 'dddecl 1'", Declarations.Parse("ddacts 1\n").Error);
        Assert.Equal("line 2 cannot be read: store orders", Declarations.Parse("dddecl 1\nstore orders\n").Error);
        Assert.Equal("line 2 cannot be read: uptime 99.95", Declarations.Parse("dddecl 1\nuptime 99.95\n").Error);
        Assert.Equal("line 2 cannot be read: store a B validated", Declarations.Parse("dddecl 1\nstore a B validated\n").Error);
    }

    [Fact]
    public void A_declared_dependency_carries_its_own_uptime_and_retry()
    {
        using Scratch scratch = new Scratch();

        // Nothing declared: one dependency is 98.95% and two are 97.91%, both short of 99.9%.
        Assert.Equal((2, 2), Of(Write(scratch, null), "acts.tolerance-gap"));

        // Store: 0.9999 x (1 - 0.01 squared) = 99.98%. Mail: the default 0.9995, retried, 99.94%.
        // Together 99.92%, and both acts meet 99.9%.
        Assert.Equal(
            (0, 2),
            Of(Write(scratch, "store orders Fix.Store.IStore uptime 0.9999 validated retries\nintegration mail Shop.Orders.IMail retries\n"), "acts.tolerance-gap"));

        // Only the store retries: the finding says how many did, and no longer says defaults.
        Assert.Equal(
            "'Shop.Orders.Closer.Close' needs 2 dependencies inline, 1 retried: 98.93% expected against 99.90% required",
            Assert.Single(Sites(Write(scratch, "store orders Fix.Store.IStore uptime 0.9999 validated retries\n"), "acts.tolerance-gap")).Value);
    }

    [Fact]
    public void An_uptime_nobody_validated_never_raises_the_expectation()
    {
        using Scratch scratch = new Scratch();
        const string Numbers = "transient-error 0\nrequired-success 0.9996\nintegration mail Shop.Orders.IMail uptime 1 validated\n";

        // Declared at 1 and not validated, the store stays at the default 0.9995, short of 99.96%.
        Assert.Equal((2, 2), Of(Write(scratch, Numbers + "store orders Fix.Store.IStore uptime 1\n"), "acts.tolerance-gap"));
        Assert.Equal((0, 2), Of(Write(scratch, Numbers + "store orders Fix.Store.IStore uptime 1 validated\n"), "acts.tolerance-gap"));

        // A lower one is taken as said.
        Assert.Equal(
            "'Shop.Billing.Single.Put' needs 1 dependency inline, with no retry seen: 99.00% expected against 99.96% required",
            Sites(Write(scratch, Numbers + "store orders Fix.Store.IStore uptime 0.99\n"), "acts.tolerance-gap")[Put]);
    }

    [Fact]
    public void A_declared_slice_is_the_slice_and_a_declared_type_is_the_concern()
    {
        using Scratch scratch = new Scratch();

        // Orders and Billing both write Order: two slices, until Shop is declared to be one.
        Assert.Equal((1, 1), Of(Write(scratch, null), "acts.slice-scatter", "Fix.Store"));
        Assert.Equal((0, 1), Of(Write(scratch, "slice Shop\n"), "acts.slice-scatter", "Fix.Store"));

        Assert.Equal((2, 2), Of(Write(scratch, null), "acts.unobserved"));
        Assert.Equal((1, 2), Of(Write(scratch, "observes Shop.Orders.IMail\n"), "acts.unobserved"));
        Assert.Equal((1, 2), Of(Write(scratch, "retries Shop.Orders.IMail\n"), "acts.mixed-concern"));
    }

    [Fact]
    public void A_declared_store_opens_the_catalogue_of_writes()
    {
        using Scratch scratch = new Scratch();
        Write(scratch, null);
        scratch.Write("switches.dddecl", "dddecl 1\nstore switches System.AppContext\n");
        string declarations = scratch.PathOf("switches.dddecl");
        string[] args = { "--assembly", scratch.PathOf("bin"), "--out", scratch.PathOf("acts") };

        Assert.Equal(0, ActsCommand.Run(args, TextWriter.Null, TextWriter.Null));
        Assert.DoesNotContain("Flags.Raise", File.ReadAllText(scratch.PathOf("acts/Shop.ddacts")), StringComparison.Ordinal);

        Assert.Equal(0, ActsCommand.Run(args.Concat(new[] { "--declarations", declarations }).ToArray(), TextWriter.Null, TextWriter.Null));
        Assert.Contains(
            "M:Shop.Billing.Flags.Raise(System.String)\tnothing that was read calls it; writes switches",
            File.ReadAllText(scratch.PathOf("acts/Shop.ddacts")),
            StringComparison.Ordinal);

        Assert.Equal(2, ActsCommand.Run(args.Concat(new[] { "--declarations", scratch.PathOf("missing") }).ToArray(), TextWriter.Null, TextWriter.Null));
        Assert.Equal(
            "Not a declarations file: " + scratch.PathOf("missing") + ".",
            FactsOptions.Parse(new[] { "--assembly", "x", "--declarations", scratch.PathOf("missing") }).Error);
    }

    private static FactsFile Write(Scratch scratch, string? declared)
    {
        string bin = scratch.PathOf("bin");

        if (!Directory.Exists(bin))
        {
            string store = Build.Assembly(bin, "Fix.Store", new Dictionary<string, string> { [scratch.PathOf("Store.cs")] = Store });
            Build.Assembly(bin, "Shop", new Dictionary<string, string> { [scratch.PathOf("Shop.cs")] = Shop }, new[] { store });
            scratch.Write("listed/Shop.ddacts", "ddacts 1\n" + Close + "\n" + Put + "\n");
        }

        List<string> args = new List<string>
        {
            "--assembly", bin, "--repo", scratch.Root, "--out", scratch.PathOf("out/facts.ddfacts"), "--acts", scratch.PathOf("listed"),
        };

        if (declared is not null)
        {
            args.Add("--declarations");
            scratch.Write("shop.dddecl", "dddecl 1\n" + declared);
            args.Add(scratch.PathOf("shop.dddecl"));
        }

        (FactsOptions? options, string? error) = FactsOptions.Parse(args);
        Assert.Null(error);
        Assert.Equal(0, FactsCommand.Run(options!, TextWriter.Null, TextWriter.Null, CancellationToken.None));

        return FactsFile.Parse(File.ReadAllText(scratch.PathOf("out/facts.ddfacts")))!;
    }

    private static (int Sites, int Opportunities) Of(FactsFile facts, string measure, string assembly = "Shop")
    {
        MeasureFact fact = Assert.Single(facts.Measures, m => m.Measure == measure && m.Assembly == assembly);
        return (fact.Sites, fact.Opportunities);
    }

    private static Dictionary<string, string> Sites(FactsFile facts, string measure) =>
        facts.Sites.Where(s => s.Measure == measure).ToDictionary(s => s.Symbol, s => s.Finding, StringComparer.Ordinal);
}
