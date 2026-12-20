using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using DecisionDriven.Analyzers.Rules;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace DecisionDriven.Analyzers.Tests.Rules;

/// <summary>
/// <c>Acts.ActsAreListed</c>: a list of acts declares single methods, and only when it cites a decision.
/// </summary>
public sealed class ActListTests
{
    // Both methods change the instance and return nothing: DD0024 wherever they are acts.
    private const string Source =
        "namespace Consumer.Orders { public sealed class Basket { private int count; "
        + "public void Add(int n, System.Collections.Generic.List<string> names) { count += n; } "
        + "public void Clear() { count = 0; } "
        + "private void Reset() { count = 0; } } }";

    private const string Add = "M:Consumer.Orders.Basket.Add(System.Int32,System.Collections.Generic.List{System.String})";

    [Fact]
    public void A_listed_method_is_an_act_and_the_method_beside_it_is_not()
    {
        Diagnostic diagnostic = Assert.Single(Run("ddacts 1\ndecision Design.BasketActs\n" + Add + "\tcalled from another assembly\n"));

        Assert.Equal("DD0024", diagnostic.Id);
        Assert.StartsWith("'Consumer.Orders.Basket.Add' ", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_list_that_cites_no_decision_is_a_proposal_and_declares_nothing()
    {
        Assert.Empty(Run("ddacts 1\n# decision <Set>.<Key>\n" + Add + "\n"));
    }

    [Fact]
    public void A_file_that_is_not_marked_as_a_list_is_not_read()
    {
        Assert.Empty(Run("ddacts 1\ndecision Design.BasketActs\n" + Add + "\n", marked: false));
    }

    [Fact]
    public void A_file_that_is_not_a_list_declares_nothing()
    {
        Assert.Empty(Run("decision Design.BasketActs\n" + Add + "\n"));
    }

    [Fact]
    public void A_list_does_not_make_a_private_method_an_act()
    {
        Assert.Empty(Run("ddacts 1\ndecision Design.BasketActs\nM:Consumer.Orders.Basket.Reset\n"));
    }

    [Fact]
    public void Several_lists_are_read_as_one()
    {
        ImmutableArray<Diagnostic> diagnostics = Run(
            "ddacts 1\ndecision Design.BasketActs\n" + Add + "\n",
            "ddacts 1\ndecision Design.BasketActs\r\nM:Consumer.Orders.Basket.Clear\r\n");

        Assert.Equal(2, diagnostics.Length);
    }

    [Fact]
    public void The_type_of_a_method_id_is_read_before_its_parameters()
    {
        Assert.Equal("T:Consumer.Orders.Basket", ActList.TypeOf(Add));
        Assert.Equal("T:Consumer.Orders.Basket", ActList.TypeOf("M:Consumer.Orders.Basket.Clear"));
        Assert.Equal("T:Consumer.Box`1", ActList.TypeOf("M:Consumer.Box`1.Put``1(``0)"));
    }

    private static ImmutableArray<Diagnostic> Run(string list, string? second = null, bool marked = true)
    {
        CSharpCompilation compilation = CSharpCompilation.Create(
            "Consumer",
            new[] { CSharpSyntaxTree.ParseText(ContractSource.File(Source), new CSharpParseOptions(LanguageVersion.Latest), cancellationToken: TestContext.Current.CancellationToken) },
            RuleHarness.PlatformReferences(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Assert.Empty(compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error));

        List<AdditionalText> files = new List<AdditionalText> { new ListText("docs/decisions/Consumer.ddacts", list) };
        if (second is not null)
        {
            files.Add(new ListText("docs/decisions/More.ddacts", second));
        }

        return compilation
            .WithAnalyzers(
                ImmutableArray.Create<DiagnosticAnalyzer>(new UnreturnedChangeAnalyzer()),
                new AnalyzerOptions(files.ToImmutableArray(), new ListOptions(marked)))
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken)
            .GetAwaiter()
            .GetResult()
            .OrderBy(d => d.Location.SourceSpan.Start)
            .ToImmutableArray();
    }

    private sealed class ListText : AdditionalText
    {
        private readonly SourceText text;

        internal ListText(string path, string text)
        {
            Path = path;
            this.text = SourceText.From(text);
        }

        public override string Path { get; }

        public override SourceText GetText(CancellationToken cancellationToken = default) => text;
    }

    private sealed class ListOptions : AnalyzerConfigOptionsProvider
    {
        private readonly bool marked;

        internal ListOptions(bool marked)
        {
            this.marked = marked;
        }

        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(new Dictionary<string, string>(StringComparer.Ordinal));

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) =>
            marked
                ? new Options(new Dictionary<string, string>(StringComparer.Ordinal) { ["build_metadata.AdditionalFiles.DdActs"] = "acts" })
                : GlobalOptions;

        private sealed class Options : AnalyzerConfigOptions
        {
            private readonly Dictionary<string, string> values;

            internal Options(Dictionary<string, string> values)
            {
                this.values = values;
            }

            public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
        }
    }
}
