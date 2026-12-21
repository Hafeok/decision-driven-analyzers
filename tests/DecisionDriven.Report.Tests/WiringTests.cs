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
/// What a host wires at startup, and what the tolerance and observation measures make of it.
/// </summary>
public sealed class WiringTests
{
    // Somebody else's registrations: built, referenced, and not among the assemblies read.
    private const string Library =
        "namespace Wire {\n"
        + "  public static class Ext {\n"
        + "    public static void AddStandardResilienceHandler(object builder) { }\n"
        + "    public static void AddHttpClientInstrumentation(object builder) { }\n"
        + "  }\n"
        + "}\n";

    private const string Defaults =
        "namespace Defaults { public static class Startup { public static void Up(object builder) {\n"
        + "  global::Wire.Ext.AddStandardResilienceHandler(builder); global::Wire.Ext.AddHttpClientInstrumentation(builder); } } }\n";

    // Notify reaches the network through a contract; File writes a file; Do needs both.
    private const string Domain =
        "namespace NAME {\n"
        + "  public interface IGateway { void Push(string to); }\n"
        + "  public sealed class HttpGateway : IGateway {\n"
        + "    private readonly System.Net.Http.HttpClient http = new System.Net.Http.HttpClient();\n"
        + "    public void Push(string to) { http.PostAsync(to, null); }\n"
        + "  }\n"
        + "  public sealed class Notifier { private readonly IGateway gateway; public Notifier(IGateway gateway) { this.gateway = gateway; }\n"
        + "    public int Notify(string to) { gateway.Push(to); return 1; } }\n"
        + "  public sealed class Filer { public int File(string name) { System.IO.File.Delete(name); return 1; } }\n"
        + "  public sealed class Both { private readonly IGateway gateway; public Both(IGateway gateway) { this.gateway = gateway; }\n"
        + "    public int Do(string name) { gateway.Push(name); System.IO.File.Delete(name); return 1; } }\n"
        + "}\n";

    // Its own method of the same name is not a registration.
    private const string Own =
        "namespace Apart { public static class Mine { public static void AddStandardResilienceHandler(object builder) { }\n"
        + "  public static void Wire(object builder) { AddStandardResilienceHandler(builder); } } }\n";

    private const string App =
        "namespace App { public static class Program { public static void Main() { Defaults.Startup.Up(new Domain.Filer()); } } }\n";

    [Fact]
    public void A_wired_retry_and_a_wired_record_cover_the_kind_of_write_they_are_for()
    {
        using Scratch scratch = new Scratch();
        FactsFile facts = Write(scratch);

        // Notify reaches only the network, which the host retries and records. A file is neither.
        Assert.Equal((2, 3), Of(facts, "acts.unobserved", "Domain"));
        Assert.Equal((2, 3), Of(facts, "acts.unretried-dependency", "Domain"));
        Assert.Equal((2, 3), Of(facts, "acts.tolerance-gap", "Domain"));

        Dictionary<string, string> unretried = Sites(facts, "acts.unretried-dependency", "Domain");
        Assert.Equal(
            "'Domain.Filer.File' needs the file system, and nothing that was read retries it",
            unretried["M:Domain.Filer.File(System.String)"]);
        Assert.Equal(
            "'Domain.Both.Do' needs the file system, and nothing that was read retries it",
            unretried["M:Domain.Both.Do(System.String)"]);

        // 0.9995 x 0.9999 for the gateway, 0.9995 x 0.99 for the file.
        Assert.Equal(
            "'Domain.Both.Do' needs 2 dependencies inline, 1 retried: 98.89% expected against 99.90% required, on default inputs",
            Sites(facts, "acts.tolerance-gap", "Domain")["M:Domain.Both.Do(System.String)"]);
    }

    [Fact]
    public void Two_inline_dependencies_fall_short_even_with_every_one_retried()
    {
        using Scratch scratch = new Scratch();

        // (0.9995 x 0.9999) squared is 99.88%, under 99.9%: no retry closes it.
        Assert.Equal(
            "'Domain.Both.Do' needs 2 dependencies inline: 99.88% expected with every one retried, against 99.90% required, on default inputs",
            Assert.Single(Sites(Write(scratch), "acts.inline-dependencies", "Domain")).Value);
    }

    [Fact]
    public void Wiring_covers_what_its_hosts_reference_and_nothing_else()
    {
        using Scratch scratch = new Scratch();
        FactsFile facts = Write(scratch);

        // Apart is referenced by no host that uses Defaults, and its own method of the same name
        // is not a registration: nothing is retried or recorded there.
        Assert.Equal((3, 3), Of(facts, "acts.unobserved", "Apart"));
        Assert.Equal((3, 3), Of(facts, "acts.unretried-dependency", "Apart"));
        Assert.Equal(
            "'Apart.Notifier.Notify' needs IGateway, and nothing that was read retries it",
            Sites(facts, "acts.unretried-dependency", "Apart")["M:Apart.Notifier.Notify(System.String)"]);
    }

    private static FactsFile Write(Scratch scratch)
    {
        string bin = scratch.PathOf("bin");
        string library = Build.Assembly(scratch.PathOf("lib"), "Wire.Lib", new Dictionary<string, string> { [scratch.PathOf("Lib.cs")] = Library });
        string defaults = Build.Assembly(bin, "Defaults", new Dictionary<string, string> { [scratch.PathOf("Defaults.cs")] = Defaults }, new[] { library });
        string domain = Build.Assembly(bin, "Domain", new Dictionary<string, string> { [scratch.PathOf("Domain.cs")] = Domain.Replace("NAME", "Domain") });
        Build.Assembly(bin, "App", new Dictionary<string, string> { [scratch.PathOf("App.cs")] = App }, new[] { defaults, domain });
        Build.Assembly(bin, "Apart", new Dictionary<string, string> { [scratch.PathOf("Apart.cs")] = Domain.Replace("NAME", "Apart") + Own });

        List<string> acts = new[] { "Domain", "Apart" }
            .SelectMany(name => new[] { name + ".Notifier.Notify", name + ".Filer.File", name + ".Both.Do" })
            .Select(method => "M:" + method + "(System.String)")
            .ToList();
        scratch.Write("listed/all.ddacts", "ddacts 1\n" + string.Join("\n", acts) + "\n");

        (FactsOptions? options, string? error) = FactsOptions.Parse(new[]
        {
            "--assembly", bin, "--repo", scratch.Root, "--out", scratch.PathOf("out/facts.ddfacts"), "--acts", scratch.PathOf("listed"),
        });
        Assert.Null(error);
        Assert.Equal(0, FactsCommand.Run(options!, TextWriter.Null, TextWriter.Null, CancellationToken.None));

        return FactsFile.Parse(File.ReadAllText(scratch.PathOf("out/facts.ddfacts")))!;
    }

    private static (int Sites, int Opportunities) Of(FactsFile facts, string measure, string assembly)
    {
        MeasureFact fact = Assert.Single(facts.Measures, m => m.Measure == measure && m.Assembly == assembly);
        return (fact.Sites, fact.Opportunities);
    }

    private static Dictionary<string, string> Sites(FactsFile facts, string measure, string assembly) =>
        facts.Sites.Where(s => s.Measure == measure && s.Assembly == assembly).ToDictionary(s => s.Symbol, s => s.Finding, StringComparer.Ordinal);
}
