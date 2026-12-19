using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using DecisionDriven.Analyzers.Facts;
using DecisionDriven.Analyzers.Rules;
using DecisionDriven.Analyzers.Tests.Ledger;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace DecisionDriven.Analyzers.Tests.Rules;

/// <summary>
/// DD0029, DD0030 and DD0031: facts a host computed, reported against a decision's tolerance.
/// </summary>
/// <remarks>
/// Every test starts from a real generator run, because the tolerance is read from the type the
/// generator emitted.
/// </remarks>
public sealed class MeasuredRuleTests
{
    private const string Measure = "seam.unused-members";

    private const string Source =
        "namespace Consumer { public interface IOrders { void Place(); void Archive(); void Purge(); } }";

    private const string Archive = "M:Consumer.IOrders.Archive";

    private const string Purge = "M:Consumer.IOrders.Purge";

    private const string Guard =
        "Do not add the attribute without a decision that answers this; if the reason is only that "
        + "the code already looked like this, take the design change.";

    private static readonly string BuildOutput = Path.Combine(Path.GetTempPath(), "dd-measured-tests", "obj", "generated");

    private static readonly string SourcePath = Path.Combine(Path.GetTempPath(), "dd-measured-tests", "Orders.cs");

    [Fact]
    public void An_accepted_tolerance_of_zero_makes_each_site_an_error_with_this_message()
    {
        // DiagnosticMessages.ExactMessageTested.
        Diagnostic diagnostic = Assert.Single(Run("max 0", accepted: true, Facts(sites: 1, opportunities: 3, Site(Archive))), d => d.Id == "DD0029");

        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("Archive", Text(diagnostic));
        Assert.Equal(
            "'IOrders.Archive' is called from nowhere in the solution. "
            + "'seam.unused-members' is 0.333 (1 of 3) against max 0 set by 'Measures.Seam'. "
            + "Decide: remove the member, or call it "
            + "| mark it [DesignDecision(typeof(<Set>.<Key>), Scope = ExceptionScope.<Scope>)] "
            + "citing the accepted decision that says so. " + Guard,
            diagnostic.GetMessage());
    }

    [Fact]
    public void With_no_tolerance_nothing_is_reported()
    {
        Assert.Empty(Run(tolerance: null, accepted: false, Facts(sites: 1, opportunities: 3, Site(Archive))));
    }

    [Fact]
    public void An_unaccepted_tolerance_makes_each_site_a_warning_that_says_so()
    {
        Diagnostic diagnostic = Assert.Single(Run("max 0", accepted: false, Facts(sites: 1, opportunities: 3, Site(Archive))));

        Assert.Equal("DD0029", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Contains("set by 'Measures.Seam', which is not accepted and does not bind yet.", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void Inside_an_accepted_tolerance_each_site_is_information_and_the_assembly_is_not_reported()
    {
        Diagnostic diagnostic = Assert.Single(Run("max 0.5", accepted: true, Facts(sites: 1, opportunities: 3, Site(Archive))));

        Assert.Equal("DD0029", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Info, diagnostic.Severity);
    }

    [Fact]
    public void Outside_an_accepted_tolerance_the_assembly_is_reported_once_with_this_message()
    {
        ImmutableArray<Diagnostic> diagnostics = Run(
            "max 0.5", accepted: true, Facts(sites: 2, opportunities: 3, Site(Archive), Site(Purge)));

        Diagnostic assembly = Assert.Single(diagnostics, d => d.Id == "DD0030");

        Assert.Equal(DiagnosticSeverity.Error, assembly.Severity);
        Assert.Equal(
            "'Consumer' is outside its tolerance on 'seam.unused-members': "
            + "'seam.unused-members' is 0.667 (2 of 3) against max 0.5 set by 'Measures.Seam'. "
            + "Decide: remove the member, or call it "
            + "| change the tolerance in a new version of the decision, accepted by whoever accepts decisions. " + Guard,
            assembly.GetMessage());

        // MeasuredRules.NewSitesAreErrorsOverTolerance: no baseline, so every site is a warning.
        Assert.All(diagnostics.Where(d => d.Id == "DD0029"), d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));
        Assert.Equal(2, diagnostics.Count(d => d.Id == "DD0029"));
    }

    [Fact]
    public void Outside_the_tolerance_a_site_new_since_the_baseline_is_an_error_and_an_old_one_a_warning()
    {
        ImmutableArray<Diagnostic> diagnostics = Run(
            "max 0.5",
            accepted: true,
            Facts(sites: 2, opportunities: 3, Site(Archive, isNew: false), Site(Purge)) + "baseline\tmain\n");

        Assert.Equal(DiagnosticSeverity.Warning, diagnostics.Single(d => d.Id == "DD0029" && Text(d) == "Archive").Severity);
        Assert.Equal(DiagnosticSeverity.Error, diagnostics.Single(d => d.Id == "DD0029" && Text(d) == "Purge").Severity);
    }

    [Fact]
    public void A_minimum_is_outside_from_below()
    {
        Assert.Contains(
            Run("min 0.9", accepted: true, Facts(sites: 1, opportunities: 3)),
            d => d.Id == "DD0030" && d.GetMessage().Contains("is 0.333 (1 of 3) against min 0.9", StringComparison.Ordinal));
    }

    [Fact]
    public void What_the_host_could_not_decide_is_shown_beside_the_value()
    {
        Diagnostic diagnostic = Assert.Single(Run("max 0", accepted: true, Facts(sites: 1, opportunities: 3, Site(Archive), unknown: 2)));

        Assert.Contains("is 0.333 (1 of 3, 2 unknown) against max 0", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_site_in_a_file_that_changed_is_unknown_and_the_stale_facts_are_said_with_this_message()
    {
        // MeasuredRules.StaleFactsAreUnknown and MissingFactsAreSaid.
        Diagnostic diagnostic = Assert.Single(Run(
            "max 0", accepted: true, Facts(sites: 1, opportunities: 3, Site(Archive)), checksum: "00"));

        Assert.Equal("DD0031", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(
            "'Measures.Seam' sets a tolerance on 'seam.unused-members' in 'Consumer', and the facts for it are stale: "
            + "1 of the assembly's files changed after they were computed. "
            + "Decide: run the facts host again, or leave it running so that it follows the changes "
            + "| remove the tolerance in a new version of the decision if the measure is no longer gated. " + Guard,
            diagnostic.GetMessage());
    }

    [Fact]
    public void An_accepted_tolerance_with_no_facts_is_an_error_with_this_message()
    {
        Diagnostic diagnostic = Assert.Single(Run("max 0", accepted: true, facts: null));

        Assert.Equal("DD0031", diagnostic.Id);
        Assert.Equal(
            "'Measures.Seam' sets a tolerance on 'seam.unused-members' in 'Consumer', and this build was given no facts for it. "
            + "Decide: run the facts host over the solution before the build, so that the measure is computed "
            + "| remove the tolerance in a new version of the decision if the measure is no longer gated. " + Guard,
            diagnostic.GetMessage());
    }

    [Fact]
    public void An_unaccepted_tolerance_with_no_facts_is_not_reported()
    {
        Assert.Empty(Run("max 0", accepted: false, facts: null));
    }

    [Fact]
    public void Facts_for_another_assembly_are_not_this_assemblys()
    {
        Diagnostic diagnostic = Assert.Single(Run(
            "max 0", accepted: true, Facts(sites: 1, opportunities: 3, Site(Archive)).Replace("\tConsumer\t", "\tOther\t", StringComparison.Ordinal)));

        Assert.Equal("DD0031", diagnostic.Id);
    }

    [Fact]
    public void A_cited_decision_on_the_symbol_excuses_the_site()
    {
        Assert.Empty(Run(
            "max 0",
            accepted: true,
            Facts(sites: 1, opportunities: 3, Site(Archive)),
            source: Source.Replace(
                "void Archive();",
                "[global::DecisionDriven.DesignDecision(typeof(object), Scope = global::DecisionDriven.ExceptionScope.Boundary)] void Archive();",
                StringComparison.Ordinal)));
    }

    [Fact]
    public void A_file_that_is_not_a_facts_file_is_no_facts()
    {
        Assert.Equal("DD0031", Assert.Single(Run("max 0", accepted: true, facts: "something else\n", wholeFile: true)).Id);
    }

    [Fact]
    public void What_is_written_is_what_is_read()
    {
        FactsFile facts = new FactsFile { Baseline = "main" };
        facts.Decide[Measure] = "remove the member, or call it";
        facts.Sources.Add(new SourceFact("Consumer", "Sha256", "ab", "/src/Orders.cs"));
        facts.Measures.Add(new MeasureFact(Measure, "Consumer", 1, 3, 2));
        facts.Sites.Add(new SiteFact(Measure, "Consumer", isNew: false, Archive, "a\tfinding"));

        string written = facts.Write();
        FactsFile read = Assert.IsType<FactsFile>(FactsFile.Parse(written));

        Assert.Equal(written, read.Write());
        Assert.Equal("main", read.Baseline);
        Assert.Equal("a finding", Assert.Single(read.Sites).Finding);
        Assert.False(read.Sites[0].IsNew);
        Assert.Equal(2, Assert.Single(read.Measures).Unknown);
        Assert.Equal("/src/Orders.cs", Assert.Single(read.Sources).Path);
    }

    private static string Site(string symbol, bool isNew = true) =>
        "site\t" + Measure + "\tConsumer\t" + (isNew ? "new" : "base") + "\t" + symbol
        + "\t'IOrders." + symbol.Substring(symbol.LastIndexOf('.') + 1) + "' is called from nowhere in the solution\n";

    private static string Facts(int sites, int opportunities, string site = "", string second = "", int unknown = 0) =>
        "decide\t" + Measure + "\tremove the member, or call it\n"
        + "measure\t" + Measure + "\tConsumer\t" + sites + "\t" + opportunities + "\t" + unknown + "\n"
        + site + second;

    private static string Text(Diagnostic diagnostic) =>
        diagnostic.Location.SourceTree!.GetText(TestContext.Current.CancellationToken).ToString(diagnostic.Location.SourceSpan);

    private static ImmutableArray<Diagnostic> Run(
        string? tolerance,
        bool accepted,
        string? facts,
        string? checksum = null,
        string source = Source,
        bool wholeFile = false)
    {
        string decision =
            "---\nset: measures\nnamespace: " + LedgerInput.Namespace + "\ndecisions:\n  - key: Seam\n    statement: \"A tolerance.\"\n"
            + (tolerance is null ? string.Empty : "    tolerance: " + Measure + " " + tolerance + "\n")
            + (accepted ? "    accepted-by: mailto:someone@example.com\n    accepted-at: 2026-01-01T00:00:00Z\n" : string.Empty)
            + "---\n";

        Compilation compilation = GeneratorHarness.Run(
            source,
            new List<GeneratorHarness.LedgerFile> { LedgerInput.AsSet(decision) },
            baseDirectory: BuildOutput,
            consumerPath: SourcePath).Compilation;

        List<AdditionalText> additional = new List<AdditionalText>();

        if (facts is not null)
        {
            SyntaxTree tree = compilation.SyntaxTrees.Single(t => t.FilePath == SourcePath);
            SourceText text = tree.GetText(TestContext.Current.CancellationToken);

            additional.Add(new FactsText(wholeFile
                ? facts
                : FactsFile.Header + "\n"
                    + "source\tConsumer\t" + text.ChecksumAlgorithm + "\t" + (checksum ?? SourceFact.Hex(text.GetChecksum())) + "\t"
                    + SourceFact.Normalise(SourcePath) + "\n"
                    + facts));
        }

        return compilation
            .WithAnalyzers(
                ImmutableArray.Create<DiagnosticAnalyzer>(new MeasuredRuleAnalyzer()),
                new AnalyzerOptions(additional.ToImmutableArray(), new FactsOptions()))
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken)
            .GetAwaiter()
            .GetResult()
            .OrderBy(d => d.Location.SourceSpan.Start)
            .ToImmutableArray();
    }

    private sealed class FactsText : AdditionalText
    {
        private readonly SourceText text;

        internal FactsText(string text)
        {
            this.text = SourceText.From(text);
        }

        public override string Path => "obj/decision-driven.ddfacts";

        public override SourceText GetText(CancellationToken cancellationToken = default) => text;
    }

    private sealed class FactsOptions : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(new Dictionary<string, string>(StringComparer.Ordinal));

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) =>
            new Options(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_metadata.AdditionalFiles.DdFacts"] = "facts",
            });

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
