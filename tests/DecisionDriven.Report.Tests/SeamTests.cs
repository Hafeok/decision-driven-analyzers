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
/// <c>seam.excess</c> and <c>seam.uncut-interfaces</c>, over assemblies compiled for real.
/// </summary>
public sealed class SeamTests
{
    // Five units of members: Read 1, Write 2, Count 1, Flush(bool) 2. With the declaration and two
    // implementations the seam is 1 + 2 + 6 = 9.
    private const string Store =
        "namespace Fix.Store {\n"
        + "  public interface IStore { int Read(); void Write(int value); int Count { get; } void Flush(bool hard); }\n"
        + "  public sealed class Disk : IStore { public int Read() => 1; public void Write(int value) { } public int Count => 0; public void Flush(bool hard) { } public int Sectors => 1; }\n"
        + "  public sealed class Memory : IStore { public int Read() => 1; public void Write(int value) { } public int Count => 0; public void Flush(bool hard) { } }\n"
        + "  public interface ILone { void Go(); void Stop(); }\n"
        + "  public sealed class Lone : ILone { public void Go() { } public void Stop() { } }\n"
        + "  public interface INever { void Never(); }\n"
        + "}\n";

    private const string Readers =
        "namespace Fix.Service {\n"
        + "  public sealed class ReaderA { public int Go(Fix.Store.IStore store) => store.Read(); }\n"
        + "  public sealed class ReaderB { public int Go(Fix.Store.IStore store) => store.Read() + store.Count; }\n"
        + "  public sealed class Writer { public void Go(Fix.Store.IStore store) { store.Write(1); store.Flush(true); } }\n"
        + "  public sealed class Runner { public void Go(Fix.Store.ILone lone) { lone.Go(); lone.Stop(); } }\n"
        + "}\n";

    [Fact]
    public void The_total_is_the_seam_and_what_each_caller_is_left_with()
    {
        using Scratch scratch = new Scratch();
        FactsFile facts = Write(scratch, Readers);

        // Seam 9. ReaderA skips Write 2, Count 1, Flush 2 = 5. ReaderB skips Write and Flush = 4.
        // Writer skips Read and Count = 2, and passes a literal flag = 1. Total 9 + 5 + 4 + 3 = 21.
        // Best found: {Count, Read} and {Flush, Write}, each 1 + 2 implementations + its members:
        // 5 + 7 = 12, ReaderA skips Count = 1, the flag stays = 1. 14.
        // ILone: seam 1 + 1 + 2 = 4, its one caller uses all of it, nothing better. Total 4.
        MeasureFact excess = Assert.Single(facts.Measures, m => m.Measure == "seam.excess" && m.Assembly == "Fix.Store");
        Assert.Equal((7, 25, 2), (excess.Sites, excess.Opportunities, excess.Unknown));

        SiteFact site = Assert.Single(facts.Sites, s => s.Measure == "seam.excess");
        Assert.Equal("T:Fix.Store.IStore", site.Symbol);
        Assert.Equal(
            "'Fix.Store.IStore' costs 21: a seam of 9 and 12 left to its 3 callers. "
            + "Best found is 14: split it into 2 roles, {Count, Read} and {Flush, Write}",
            site.Finding);
        Assert.Equal("restructure the interface as the best found says", facts.Decide["seam.excess"]);
    }

    [Fact]
    public void An_interface_with_one_implementation_or_one_caller_cuts_no_edge()
    {
        using Scratch scratch = new Scratch();
        FactsFile facts = Write(scratch, Readers);

        // IStore has two implementations and three callers. ILone has one of each. INever has no
        // caller among what was read, and is unknown.
        MeasureFact uncut = Assert.Single(facts.Measures, m => m.Measure == "seam.uncut-interfaces" && m.Assembly == "Fix.Store");
        Assert.Equal((1, 2, 1), (uncut.Sites, uncut.Opportunities, uncut.Unknown));

        SiteFact site = Assert.Single(facts.Sites, s => s.Measure == "seam.uncut-interfaces");
        Assert.Equal("T:Fix.Store.ILone", site.Symbol);
        Assert.Equal(
            "'Fix.Store.ILone' has 1 implementation and 1 caller among what was read, so it cuts no edge between them",
            site.Finding);
    }

    [Fact]
    public void A_cast_down_to_an_implementation_is_left_to_the_caller()
    {
        using Scratch scratch = new Scratch();
        FactsFile with = Write(scratch, Readers.Replace(
            "public int Go(Fix.Store.IStore store) => store.Read();",
            "public int Go(Fix.Store.IStore store) => store is Fix.Store.Disk disk ? disk.Sectors : store.Read();",
            StringComparison.Ordinal));

        MeasureFact excess = Assert.Single(with.Measures, m => m.Measure == "seam.excess" && m.Assembly == "Fix.Store");

        // One more unit in the total, and no split takes it away.
        Assert.Equal((7, 26), (excess.Sites, excess.Opportunities));
    }

    [Fact]
    public void A_member_nobody_calls_is_dropped_in_the_best_found()
    {
        using Scratch scratch = new Scratch();
        FactsFile facts = Write(
            scratch,
            "namespace Fix.Service {\n"
            + "  public sealed class A { public int Go(Fix.Store.IStore store) => store.Read() + store.Count; }\n"
            + "  public sealed class B { public int Go(Fix.Store.IStore store) => store.Count + store.Read(); }\n"
            + "}\n");

        SiteFact site = Assert.Single(facts.Sites, s => s.Measure == "seam.excess");

        // Seam 9, each caller skips Write and Flush = 4: 17. Without them: 1 + 2 + 2 = 5.
        Assert.Equal(
            "'Fix.Store.IStore' costs 17: a seam of 9 and 8 left to its 2 callers. Best found is 5: drop Flush, Write",
            site.Finding);
    }

    private static FactsFile Write(Scratch scratch, string service)
    {
        string bin = scratch.PathOf("bin");
        string store = Build.Assembly(bin, "Fix.Store", new Dictionary<string, string> { [scratch.PathOf("Store.cs")] = Store });
        Build.Assembly(bin, "Fix.Service", new Dictionary<string, string> { [scratch.PathOf("Service.cs")] = service }, new[] { store });

        string written = scratch.PathOf("out/facts.ddfacts");
        (FactsOptions? options, string? error) = FactsOptions.Parse(new[] { "--assembly", bin, "--repo", scratch.Root, "--out", written });
        Assert.Null(error);
        Assert.Equal(0, FactsCommand.Run(options!, TextWriter.Null, TextWriter.Null, CancellationToken.None));

        return FactsFile.Parse(File.ReadAllText(written))!;
    }
}
