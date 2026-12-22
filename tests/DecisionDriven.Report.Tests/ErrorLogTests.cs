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
/// The act rules' own counts, read from a compiler error log in place of the command's reading.
/// </summary>
public sealed class ErrorLogTests
{
    private const string Shop =
        "namespace Shop {\n"
        + "  public sealed class Order { public int Total { get; set; } }\n"
        + "  public sealed class Handler {\n"
        + "    public void Close(Order order) { order.Total = 1; }\n"
        + "    public Order Price(Order order) { order.Total = 2; return order; }\n"
        + "  }\n"
        + "}\n";

    // A result as the compiler writes it for DD0032: the numbers and the sites are custom properties.
    private const string Log =
        "{ \"version\": \"2.1.0\", \"runs\": [ { \"results\": [\n"
        + "  { \"ruleId\": \"CS0168\", \"level\": \"warning\", \"message\": { \"text\": \"unused\" } },\n"
        + "  { \"ruleId\": \"DD0032\", \"level\": \"note\", \"message\": { \"text\": \"'Shop': acts.unreturned-change counts 1 of 5 acts.\" },\n"
        + "    \"properties\": { \"warningLevel\": 1, \"customProperties\": {\n"
        + "      \"assembly\": \"Shop\", \"measure\": \"acts.unreturned-change\", \"sites\": \"1\", \"opportunities\": \"5\",\n"
        + "      \"site.0\": \"M:Shop.Handler.Close(Shop.Order)\\tthe rule's own words\" } } }\n"
        + "] } ] }\n";

    [Fact]
    public void A_count_in_the_log_replaces_what_was_read_from_the_assembly()
    {
        using Scratch scratch = new Scratch();

        // Read from the assembly, both acts change what their parameter holds.
        FactsFile own = Write(scratch);
        Assert.Equal((2, 2), Of(own, "acts.unreturned-change"));

        scratch.Write("logs/obj/Shop.sarif", Log);
        FactsFile fromRules = Write(scratch, "--errorlog", scratch.PathOf("logs"));

        Assert.Equal((1, 5), Of(fromRules, "acts.unreturned-change"));
        SiteFact site = Assert.Single(fromRules.Sites, s => s.Measure == "acts.unreturned-change");
        Assert.Equal("M:Shop.Handler.Close(Shop.Order)", site.Symbol);
        Assert.Equal("the rule's own words", site.Finding);

        // A measure the log does not count is left as the command read it.
        Assert.Equal(Of(own, "acts.write-spread"), Of(fromRules, "acts.write-spread"));
    }

    [Fact]
    public void A_file_that_is_not_an_error_log_is_exit_code_1()
    {
        using Scratch scratch = new Scratch();
        Write(scratch);
        scratch.Write("not.sarif", "ddfacts 1\n");

        (FactsOptions? options, _) = FactsOptions.Parse(new[]
        {
            "--assembly", scratch.PathOf("bin"), "--out", scratch.PathOf("out/f.ddfacts"), "--errorlog", scratch.PathOf("not.sarif"),
        });
        StringWriter errors = new StringWriter();

        Assert.Equal(1, FactsCommand.Run(options!, TextWriter.Null, errors, CancellationToken.None));
        Assert.Contains("Not an error log: " + scratch.PathOf("not.sarif"), errors.ToString(), StringComparison.Ordinal);
    }

    private static FactsFile Write(Scratch scratch, params string[] more)
    {
        string bin = scratch.PathOf("bin");

        if (!Directory.Exists(bin))
        {
            Build.Assembly(bin, "Shop", new Dictionary<string, string> { [scratch.PathOf("Shop.cs")] = Shop });
            scratch.Write("listed/Shop.ddacts", "ddacts 1\nM:Shop.Handler.Close(Shop.Order)\nM:Shop.Handler.Price(Shop.Order)\n");
        }

        List<string> args = new List<string>
        {
            "--assembly", bin, "--repo", scratch.Root, "--out", scratch.PathOf("out/facts.ddfacts"), "--acts", scratch.PathOf("listed"),
        };
        args.AddRange(more);

        (FactsOptions? options, string? error) = FactsOptions.Parse(args);
        Assert.Null(error);
        Assert.Equal(0, FactsCommand.Run(options!, TextWriter.Null, TextWriter.Null, CancellationToken.None));

        return FactsFile.Parse(File.ReadAllText(scratch.PathOf("out/facts.ddfacts")))!;
    }

    private static (int Sites, int Opportunities) Of(FactsFile facts, string measure)
    {
        MeasureFact fact = Assert.Single(facts.Measures, m => m.Measure == measure && m.Assembly == "Shop");
        return (fact.Sites, fact.Opportunities);
    }
}
