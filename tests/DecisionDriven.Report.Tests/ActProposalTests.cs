using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DecisionDriven.Analyzers.Rules;
using DecisionDriven.Report.Acts;
using DecisionDriven.Report.Tests.Fixtures;
using Xunit;

namespace DecisionDriven.Report.Tests;

/// <summary>
/// <c>decisiondriven-report acts</c>, over assemblies compiled for real.
/// </summary>
public sealed class ActProposalTests
{
    private const string Store =
        "namespace Fix.Store {\n"
        + "  public interface IStore { void Save(string name); string Load(string name); }\n"
        + "  public sealed class FileStore : IStore {\n"
        + "    public void Save(string name) => System.IO.File.WriteAllText(name, name);\n"
        + "    public string Load(string name) => System.IO.File.ReadAllText(name);\n"
        + "    public int Size(string name) => name.Length;\n"
        + "  }\n"
        + "  public interface IRelay { void Pass(string name); }\n"
        + "  public sealed class Relay : IRelay { private readonly IStore store; public Relay(IStore store) { this.store = store; } public void Pass(string name) => store.Save(name); }\n"
        + "  public static class Remote {\n"
        + "    public static System.Threading.Tasks.Task<string> Fetch(System.Net.Http.HttpClient client) => client.GetStringAsync(\"http://x\");\n"
        + "    public static System.Threading.Tasks.Task Ask(System.Net.Http.HttpClient client) =>\n"
        + "      client.SendAsync(new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, \"http://x\"));\n"
        + "    public static System.Threading.Tasks.Task Tell(System.Net.Http.HttpClient client) =>\n"
        + "      client.SendAsync(new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post, \"http://x\"));\n"
        + "    public static async System.Threading.Tasks.Task Forget(string name) { await System.Threading.Tasks.Task.Yield(); System.IO.File.Delete(name); }\n"
        + "    public static void Each(System.Collections.Generic.List<string> names) => names.ForEach(name => System.IO.File.Delete(name));\n"
        + "  }\n"
        + "}\n";

    private const string Service =
        "namespace Fix.Service {\n"
        + "  public sealed class Handler {\n"
        + "    private readonly Fix.Store.IStore store;\n"
        + "    public Handler(Fix.Store.IStore store) { this.store = store; }\n"
        + "    public void Handle(string name) { Step(name); }\n"
        + "    public void Handle(string name, int times) { Step(name); }\n"
        + "    internal void Step(string name) { store.Save(name); }\n"
        + "    public string Show(string name) => store.Load(name);\n"
        + "    public void Far(Fix.Store.IRelay relay, string name) => relay.Pass(name);\n"
        + "    private void Hidden(string name) { store.Save(name); }\n"
        + "  }\n"
        + "  public sealed class Wiring {\n"
        + "    public System.Action<string> Wire(Handler handler) => handler.Step2;\n"
        + "  }\n"
        + "  public static class Extra { public static void Step2(this Handler handler, string name) => System.IO.File.Delete(name); }\n"
        + "}\n";

    [Fact]
    public void A_method_on_a_boundary_that_reaches_a_write_outside_the_process_is_proposed_and_no_other()
    {
        using Scratch scratch = new Scratch();
        Dictionary<string, string> proposed = Propose(scratch, out string output);

        Assert.Equal(
            new[]
            {
                "M:Fix.Service.Extra.Step2(Fix.Service.Handler,System.String)",
                "M:Fix.Service.Handler.Handle(System.String)",
                "M:Fix.Service.Handler.Handle(System.String,System.Int32)",
                "M:Fix.Store.FileStore.Save(System.String)",
                "M:Fix.Store.Relay.Pass(System.String)",
                "M:Fix.Store.Remote.Each(System.Collections.Generic.List{System.String})",
                "M:Fix.Store.Remote.Forget(System.String)",
                "M:Fix.Store.Remote.Tell(System.Net.Http.HttpClient)",
            },
            proposed.Keys.OrderBy(id => id, StringComparer.Ordinal));

        Assert.StartsWith("7 acts proposed of ", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_proposal_says_which_boundary_it_is_on_and_what_it_reaches()
    {
        using Scratch scratch = new Scratch();
        Dictionary<string, string> proposed = Propose(scratch, out _);

        Assert.Equal("implements a contract; writes the file system", proposed["M:Fix.Store.FileStore.Save(System.String)"]);
        // Handle hands the name to the store through the contract: the write is one contract away.
        Assert.Equal("nothing that was read calls it; writes the file system; through 1 contract", proposed["M:Fix.Service.Handler.Handle(System.String)"]);
        Assert.Equal("handed over as a delegate; writes the file system", proposed["M:Fix.Service.Extra.Step2(Fix.Service.Handler,System.String)"]);
        Assert.Equal("nothing that was read calls it; writes the network", proposed["M:Fix.Store.Remote.Tell(System.Net.Http.HttpClient)"]);
    }

    [Fact]
    public void A_list_is_written_as_a_proposal_that_cites_no_decision()
    {
        using Scratch scratch = new Scratch();
        Propose(scratch, out _);

        string text = File.ReadAllText(scratch.PathOf("out/Fix.Store.ddacts"));
        ActList? list = ActList.Parse(text);

        Assert.NotNull(list);
        Assert.Null(list!.Decision);
        Assert.Equal(5, list.Methods.Count);

        // The line a person adds is the only thing between the proposal and a declaration.
        Assert.Equal("Design.Acts", ActList.Parse(text + "decision Design.Acts\n")!.Decision);
    }

    [Fact]
    public void A_method_further_than_one_contract_from_its_write_is_left_as_a_comment()
    {
        using Scratch scratch = new Scratch();
        Dictionary<string, string> proposed = Propose(scratch, out string output);

        // Far calls IRelay.Pass, whose implementation calls IStore.Save, whose implementation writes.
        Assert.DoesNotContain("M:Fix.Service.Handler.Far(Fix.Store.IRelay,System.String)", proposed.Keys);
        Assert.Contains(
            "# M:Fix.Service.Handler.Far(Fix.Store.IRelay,System.String)\tnothing that was read calls it; writes the file system; through 2 contracts",
            File.ReadAllLines(scratch.PathOf("out/Fix.Service.ddacts")));
        Assert.Contains("; 1 more are on a boundary and further than 1 contract from a write, and are left as comments; ", output, StringComparison.Ordinal);
    }

    [Fact]
    public void How_far_is_a_setting()
    {
        using Scratch scratch = new Scratch();

        Assert.Contains("M:Fix.Service.Handler.Far(Fix.Store.IRelay,System.String)", Propose(scratch, out _, "--within", "2").Keys);

        Dictionary<string, string> direct = Propose(scratch, out _, "--within", "0");
        Assert.Contains("M:Fix.Store.FileStore.Save(System.String)", direct.Keys);
        Assert.DoesNotContain("M:Fix.Service.Handler.Handle(System.String)", direct.Keys);

        Assert.Equal(2, ActsCommand.Run(new[] { "--assembly", scratch.PathOf("bin"), "--within", "near" }, TextWriter.Null, TextWriter.Null));
    }

    [Fact]
    public void A_command_line_it_cannot_read_is_exit_code_2_and_nothing_to_read_is_1()
    {
        using Scratch scratch = new Scratch();

        Assert.Equal(2, ActsCommand.Run(Array.Empty<string>(), TextWriter.Null, TextWriter.Null));
        Assert.Equal(2, ActsCommand.Run(new[] { "--nonsense", "x" }, TextWriter.Null, TextWriter.Null));
        Assert.Equal(1, ActsCommand.Run(new[] { "--assembly", scratch.PathOf("nothing-here") }, TextWriter.Null, TextWriter.Null));
    }

    private static Dictionary<string, string> Propose(Scratch scratch, out string output, params string[] more)
    {
        string bin = scratch.PathOf("bin");

        if (!Directory.Exists(bin))
        {
            string store = Build.Assembly(bin, "Fix.Store", new Dictionary<string, string> { [scratch.PathOf("Store.cs")] = Store });
            // Written by a generator, as its file name says: never an act, whatever it does.
            Build.Assembly(
                bin,
                "Fix.Service",
                new Dictionary<string, string>
                {
                    [scratch.PathOf("Service.cs")] = Service,
                    [scratch.PathOf("obj/Wipe.g.cs")] =
                        "namespace Fix.Service { public static class Generated { public static void Wipe(string name) => System.IO.File.Delete(name);\n"
                        + "  public static async System.Threading.Tasks.Task WipeAsync(string name) { await System.Threading.Tasks.Task.Yield(); System.IO.File.Delete(name); } } }",
                },
                new[] { store });
        }

        if (Directory.Exists(scratch.PathOf("out")))
        {
            Directory.Delete(scratch.PathOf("out"), recursive: true);
        }

        StringWriter written = new StringWriter();
        Assert.Equal(0, ActsCommand.Run(new[] { "--assembly", bin, "--out", scratch.PathOf("out") }.Concat(more).ToArray(), written, TextWriter.Null));
        output = written.ToString();

        Dictionary<string, string> proposed = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (string file in Directory.EnumerateFiles(scratch.PathOf("out"), "*.ddacts"))
        {
            foreach (string line in File.ReadAllLines(file).Where(l => l.StartsWith("M:", StringComparison.Ordinal)))
            {
                string[] parts = line.Split('\t');
                proposed[parts[0]] = parts[1];
            }
        }

        return proposed;
    }
}
