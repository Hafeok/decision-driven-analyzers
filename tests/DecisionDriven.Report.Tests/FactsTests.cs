using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using DecisionDriven.Analyzers.Facts;
using DecisionDriven.Report.Facts;
using DecisionDriven.Report.Tests.Fixtures;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace DecisionDriven.Report.Tests;

/// <summary>
/// <c>decisiondriven-report facts</c>, over assemblies compiled for real.
/// </summary>
public sealed class FactsTests
{
    private const string Store =
        "namespace Fix.Store {\n"
        + "  public interface IStore { int Read(); void Write(int value); void Write(string value); int Count { get; } event System.Action Changed; }\n"
        + "  public interface IUncalled { void Never(); int Either { get; } }\n"
        + "  public sealed class Store : IStore {\n"
        + "    public int Read() => 1; public void Write(int value) { } public void Write(string value) { } public int Count => 0;\n"
        + "    public event System.Action Changed { add { } remove { } }\n"
        + "  }\n"
        + "}\n";

    private const string Service =
        "namespace Fix.Service {\n"
        + "  public sealed class Reader { public int Go(Fix.Store.IStore store) { store.Write(\"x\"); return store.Read(); } }\n"
        + "}\n";

    [Fact]
    public void A_member_nothing_calls_is_a_site_and_an_interface_nothing_calls_is_unknown()
    {
        using Scratch scratch = new Scratch();
        FactsFile facts = Write(scratch, out _);

        MeasureFact store = Assert.Single(facts.Measures, m => m.Measure == "seam.unused-members" && m.Assembly == "Fix.Store");

        // IStore has four members, because the two Write overloads are one. Read and Write are
        // called from the other assembly. IUncalled's two members are unknown, not unused.
        Assert.Equal(("seam.unused-members", 2, 4, 2), (store.Measure, store.Sites, store.Opportunities, store.Unknown));

        Assert.Equal(
            new[] { "E:Fix.Store.IStore.Changed", "P:Fix.Store.IStore.Count" },
            facts.Sites.Where(site => site.Measure == "seam.unused-members").Select(site => site.Symbol).OrderBy(id => id, StringComparer.Ordinal));

        SiteFact count = Assert.Single(facts.Sites, site => site.Symbol == "P:Fix.Store.IStore.Count");
        Assert.Equal(
            "Nothing that was read calls 'Fix.Store.IStore.Count', and every implementer of the interface carries it",
            count.Finding);
        Assert.Equal("remove the member from the interface, or call it", facts.Decide["seam.unused-members"]);

        // An assembly with no interface still gets its record: no facts and a value of nothing are
        // different things to DD0031.
        MeasureFact service = Assert.Single(facts.Measures, m => m.Measure == "seam.unused-members" && m.Assembly == "Fix.Service");
        Assert.Equal((0, 0, 0), (service.Sites, service.Opportunities, service.Unknown));
    }

    [Fact]
    public void The_site_ids_are_the_ones_the_compiler_gives_the_symbols()
    {
        using Scratch scratch = new Scratch();
        FactsFile facts = Write(scratch, out _);

        CSharpCompilation compilation = Build.Compilation(
            "Fix.Store",
            new Dictionary<string, string> { [scratch.PathOf("Store.cs")] = Store });

        HashSet<string?> ids = new HashSet<string?>(
            compilation.GetTypeByMetadataName("Fix.Store.IStore")!.GetMembers().Select(member => member.GetDocumentationCommentId()));

        Assert.All(facts.Sites.Where(site => site.Measure == "seam.unused-members"), site => Assert.Contains(site.Symbol, ids));

        // The seam measures report at the interface itself.
        Assert.All(facts.Sites.Where(site => site.Measure != "seam.unused-members"), site => Assert.Equal("T:Fix.Store.IStore", site.Symbol));
    }

    [Fact]
    public void The_source_records_carry_the_checksum_the_compiler_holds_for_each_file()
    {
        using Scratch scratch = new Scratch();
        FactsFile facts = Write(scratch, out _);

        SourceFact source = Assert.Single(facts.Sources, s => s.Assembly == "Fix.Store");

        Microsoft.CodeAnalysis.Text.SourceText text = CSharpSyntaxTree
            .ParseText(Store, path: scratch.PathOf("Store.cs"), encoding: System.Text.Encoding.UTF8, cancellationToken: TestContext.Current.CancellationToken)
            .GetText(TestContext.Current.CancellationToken);

        Assert.Equal(SourceFact.Normalise(scratch.PathOf("Store.cs")), source.Path);
        Assert.Equal(text.ChecksumAlgorithm.ToString(), source.Algorithm);
        Assert.Equal(SourceFact.Hex(text.GetChecksum()), source.Checksum, ignoreCase: true);
    }

    [Fact]
    public void A_mapped_source_root_is_put_back_under_the_repository()
    {
        string root = Path.Combine(Path.GetTempPath(), "repo");

        Assert.Equal(
            SourceFact.Normalise(Path.Combine(root, "src/A/B.cs")),
            SourceRecords.AsCompiled("/_/src/A/B.cs", root));
        Assert.Equal("C:/work/src/A/B.cs", SourceRecords.AsCompiled(@"C:\work\src\A\B.cs", root));
    }

    [Fact]
    public void A_site_in_the_baseline_is_base_and_any_other_is_new()
    {
        using Scratch scratch = new Scratch();
        FactsFile first = Write(scratch, out string written);
        Assert.All(first.Sites, site => Assert.True(site.IsNew));
        Assert.Null(first.Baseline);

        // The baseline: the first facts, less one site.
        FactsFile earlier = FactsFile.Parse(File.ReadAllText(written))!;
        earlier.Sites.RemoveAll(site => site.Symbol == "P:Fix.Store.IStore.Count");
        string baseline = scratch.PathOf("earlier.ddfacts");
        File.WriteAllText(baseline, earlier.Write());

        FactsFile second = Write(scratch, out _, "--baseline", baseline);

        Assert.Equal("earlier.ddfacts", second.Baseline);
        Assert.True(Assert.Single(second.Sites, site => site.Symbol == "P:Fix.Store.IStore.Count").IsNew);
        Assert.False(Assert.Single(second.Sites, site => site.Symbol == "E:Fix.Store.IStore.Changed").IsNew);
    }

    [Fact]
    public void The_file_is_left_alone_when_nothing_in_it_changed()
    {
        using Scratch scratch = new Scratch();
        Write(scratch, out string written);

        DateTime stamp = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(written, stamp);

        Assert.Equal(0, Run(scratch, out _, out _));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(written));
    }

    [Fact]
    public void Nothing_to_read_and_an_unreadable_baseline_are_exit_code_1()
    {
        using Scratch scratch = new Scratch();
        Directory.CreateDirectory(scratch.PathOf("empty"));

        (FactsOptions? none, _) = FactsOptions.Parse(new[] { "--assembly", scratch.PathOf("empty"), "--out", scratch.PathOf("f.ddfacts") });
        StringWriter errors = new StringWriter();
        Assert.Equal(1, FactsCommand.Run(none!, TextWriter.Null, errors, CancellationToken.None));
        Assert.Contains("No assembly could be read", errors.ToString(), StringComparison.Ordinal);

        scratch.Write("not.ddfacts", "something else\n");
        Assert.Equal(1, Run(scratch, out _, out string said, "--baseline", scratch.PathOf("not.ddfacts")));
        Assert.Contains("Not a facts file", said, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(new string[0], "Nothing to read: give at least one --assembly.")]
    [InlineData(new[] { "--assembly" }, "--assembly needs a value.")]
    [InlineData(new[] { "--assembly", "a", "--nope", "b" }, "Unknown option --nope.")]
    public void A_command_line_that_cannot_be_understood_says_why(string[] args, string error)
    {
        (FactsOptions? options, string? said) = FactsOptions.Parse(args);

        Assert.Null(options);
        Assert.Equal(error, said);
    }

    [Fact]
    public async System.Threading.Tasks.Task Watch_writes_the_facts_again_when_an_assembly_changes()
    {
        using Scratch scratch = new Scratch();
        string bin = Compile(scratch, Service);
        string target = scratch.PathOf("out/facts.ddfacts");

        (FactsOptions? options, _) = FactsOptions.Parse(new[] { "--assembly", bin, "--out", target, "--watch" });
        using CancellationTokenSource stop = new CancellationTokenSource(TimeSpan.FromSeconds(60));

        System.Threading.Tasks.Task<int> running = System.Threading.Tasks.Task.Run(
            () => FactsCommand.Run(options!, TextWriter.Null, TextWriter.Null, stop.Token),
            TestContext.Current.CancellationToken);

        Until(() => File.Exists(target) && File.ReadAllText(target).Contains("E:Fix.Store.IStore.Changed", StringComparison.Ordinal), stop.Token);

        // Now something subscribes to the event, and the site goes away without the command being
        // run again. Retried, because where an open file cannot be replaced the command may still
        // be holding the assemblies it has just read.
        string subscribed = Service.Replace(
            "store.Write(\"x\");",
            "store.Write(\"x\"); store.Changed += () => { };",
            StringComparison.Ordinal);

        Until(
            () =>
            {
                Compile(scratch, subscribed);
                return true;
            },
            stop.Token);

        Until(() => !File.ReadAllText(target).Contains("E:Fix.Store.IStore.Changed", StringComparison.Ordinal), stop.Token);

        stop.Cancel();
        Assert.Equal(0, await running);
    }

    private static void Until(Func<bool> holds, CancellationToken stop)
    {
        while (true)
        {
            try
            {
                if (holds())
                {
                    return;
                }
            }
            catch (IOException)
            {
                // Being written.
            }

            Assert.False(stop.IsCancellationRequested, "The facts were not written in time.");
            Thread.Sleep(100);
        }
    }

    private static string Compile(Scratch scratch, string service)
    {
        string bin = scratch.PathOf("bin");

        string store = Build.Assembly(bin, "Fix.Store", new Dictionary<string, string> { [scratch.PathOf("Store.cs")] = Store });
        Build.Assembly(bin, "Fix.Service", new Dictionary<string, string> { [scratch.PathOf("Service.cs")] = service }, new[] { store });

        return bin;
    }

    private static int Run(Scratch scratch, out string written, out string errors, params string[] more)
    {
        string bin = Compile(scratch, Service);
        written = scratch.PathOf("out/facts.ddfacts");

        List<string> args = new List<string> { "--assembly", bin, "--repo", scratch.Root, "--out", written };
        args.AddRange(more);

        (FactsOptions? options, string? error) = FactsOptions.Parse(args);
        Assert.Null(error);

        StringWriter said = new StringWriter();
        int code = FactsCommand.Run(options!, TextWriter.Null, said, CancellationToken.None);
        errors = said.ToString();
        return code;
    }

    private static FactsFile Write(Scratch scratch, out string written, params string[] more)
    {
        Assert.Equal(0, Run(scratch, out written, out _, more));
        return FactsFile.Parse(File.ReadAllText(written))!;
    }
}
