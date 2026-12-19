using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DecisionDriven.Analyzers.Rules;
using Microsoft.CodeAnalysis;
using Xunit;

namespace DecisionDriven.Analyzers.Tests.Ledger;

/// <summary>
/// A tolerance on a decision: read from the front matter, carried on the generated type, and read
/// back by the rules (<c>MeasuredRules.ToleranceIsOnADecision</c>).
/// </summary>
public sealed class ToleranceTests
{
    private const string Empty = "internal sealed class Nothing { }";

    private static readonly string BuildOutput = Path.Combine(Path.GetTempPath(), "dd-tolerance-tests", "obj", "generated");

    [Fact]
    public void A_tolerance_is_carried_on_the_generated_type()
    {
        GeneratorHarness.Result result = Generate(Decision("Spread", "seam.unused-members max 0.05 Consumer"));

        Assert.Empty(result.GeneratorDiagnostics);
        Assert.Contains(
            "public const string Tolerance = \"seam.unused-members max 0.05 Consumer\";",
            result.GeneratedSource("DecisionDriven.Ledger.SampleNs.g.cs") ?? string.Empty,
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_decision_without_a_tolerance_is_emitted_as_before()
    {
        GeneratorHarness.Result result = Generate(Decision("Plain", tolerance: null));

        Assert.DoesNotContain("Tolerance", result.GeneratedSource("DecisionDriven.Ledger.SampleNs.g.cs") ?? string.Empty, StringComparison.Ordinal);
        Assert.True(Tolerances.Read(result.Compilation).None);
    }

    [Theory]
    [InlineData("seam.unused-members")]
    [InlineData("seam.unused-members most 0.05")]
    [InlineData("seam.unused-members max five")]
    [InlineData("seam.unused-members max 1.5")]
    [InlineData("seam.unused-members max -0.1")]
    [InlineData("seam.unused-members max 0.05 Consumer and more")]
    public void A_tolerance_that_cannot_be_read_is_an_error_with_this_message(string text)
    {
        GeneratorHarness.Result result = Generate(Decision("Spread", text));

        Diagnostic diagnostic = Assert.Single(result.GeneratorDiagnostics);

        Assert.Equal("DDGEN0007", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(
            "set.md: the tolerance '" + text + "' on decision 'Spread' is not "
            + "'<measure> max|min <number between 0 and 1> [<assembly name or prefix>]'. "
            + "Decide: write it in that form, or remove the line if the decision sets no tolerance. "
            + "A tolerance that cannot be read is not applied, and the measure it names is then gated by nothing.",
            diagnostic.GetMessage());
        Assert.True(Tolerances.Read(result.Compilation).None);
    }

    [Fact]
    public void An_accepted_tolerance_binds_and_names_its_decision()
    {
        Tolerances tolerances = Tolerances.Read(Generate(Decision("Spread", "seam.unused-members max 0.05", accepted: true)).Compilation);

        Tolerances.Entry entry = Assert.IsType<Tolerances.Entry>(tolerances.For("seam.unused-members", "Consumer"));

        Assert.Equal("Measures.Spread", entry.Decision);
        Assert.Equal(Tolerances.Acceptance.Accepted, entry.Acceptance);
        Assert.True(entry.Exceeded(0.06));
        Assert.False(entry.Exceeded(0.05));
        Assert.Single(tolerances.Binding("Consumer"));
    }

    [Fact]
    public void An_unaccepted_tolerance_is_read_and_does_not_bind()
    {
        Tolerances tolerances = Tolerances.Read(Generate(Decision("Spread", "seam.unused-members max 0.05")).Compilation);

        Assert.Equal(Tolerances.Acceptance.Unaccepted, tolerances.For("seam.unused-members", "Consumer")?.Acceptance);
        Assert.Empty(tolerances.Binding("Consumer"));
    }

    [Fact]
    public void A_revoked_decision_sets_no_tolerance()
    {
        Tolerances tolerances = Tolerances.Read(
            Generate(Decision("Spread", "seam.unused-members max 0.05", accepted: true, revoked: true)).Compilation);

        Assert.Null(tolerances.For("seam.unused-members", "Consumer"));
    }

    [Fact]
    public void The_tightest_accepted_tolerance_that_covers_the_assembly_applies()
    {
        Tolerances tolerances = Tolerances.Read(Generate(
            Decision("Loose", "seam.unused-members max 0.2", accepted: true)
            + Decision("Tight", "seam.unused-members max 0.1 Consumer", accepted: true)
            + Decision("Elsewhere", "seam.unused-members max 0 Other.", accepted: true)
            + Decision("Proposed", "seam.unused-members max 0.01")
            + Decision("Another", "acts.write-spread max 0.3", accepted: true)).Compilation);

        Assert.Equal("Measures.Tight", tolerances.For("seam.unused-members", "Consumer")?.Decision);
        Assert.Equal("Measures.Loose", tolerances.For("seam.unused-members", "Elsewhere")?.Decision);
        Assert.Equal("Measures.Elsewhere", tolerances.For("seam.unused-members", "Other.Parts")?.Decision);
        Assert.Equal(
            new[] { "Measures.Another", "Measures.Tight" },
            tolerances.Binding("Consumer").Select(entry => entry.Decision).OrderBy(name => name, StringComparer.Ordinal));
    }

    [Fact]
    public void A_minimum_is_exceeded_from_below()
    {
        Tolerances tolerances = Tolerances.Read(Generate(Decision("Covered", "work.covered-sites min 0.9", accepted: true)).Compilation);

        Tolerances.Entry entry = Assert.IsType<Tolerances.Entry>(tolerances.For("work.covered-sites", "Consumer"));

        Assert.True(entry.Exceeded(0.8));
        Assert.False(entry.Exceeded(0.95));
    }

    [Fact]
    public void A_tolerance_typed_by_hand_into_a_look_alike_type_sets_nothing()
    {
        // DecisionsAsTypes.AttributeArgumentsMustBeGenerated.
        const string Forged =
            "namespace DecisionDriven.Ledger.SampleNs { public static class Measures { public const string SetId = \"measures\"; "
            + "public static class Forged { public const string Id = \"x\"; public const string Key = \"Forged\"; public const string Namespace = \"sample-ns\"; "
            + "public const string Tolerance = \"seam.unused-members max 1\"; } } }";

        GeneratorHarness.Result result = GeneratorHarness.Run(Forged, new List<GeneratorHarness.LedgerFile>(), baseDirectory: BuildOutput);

        Assert.True(Tolerances.Read(result.Compilation).None);
    }

    private static string Decision(string key, string? tolerance, bool accepted = false, bool revoked = false) =>
        "  - key: " + key + "\n"
        + "    statement: \"A tolerance.\"\n"
        + (tolerance is null ? string.Empty : "    tolerance: " + tolerance + "\n")
        + (accepted ? "    accepted-by: mailto:someone@example.com\n    accepted-at: 2026-01-01T00:00:00Z\n" : string.Empty)
        + (revoked ? "    revoked-at: 2026-02-01T00:00:00Z\n" : string.Empty);

    private static GeneratorHarness.Result Generate(string decisions) =>
        GeneratorHarness.Run(
            Empty,
            new List<GeneratorHarness.LedgerFile>
            {
                LedgerInput.AsSet("---\nset: measures\nnamespace: " + LedgerInput.Namespace + "\ndecisions:\n" + decisions + "---\n"),
            },
            baseDirectory: BuildOutput);
}
