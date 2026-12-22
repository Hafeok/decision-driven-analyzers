using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DecisionDriven.Analyzers.Tests.Ledger;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;
using Xunit;

namespace DecisionDriven.Analyzers.Tests.Rules;

/// <summary>
/// Runs a rule over a compilation whose references are real assemblies.
/// </summary>
/// <remarks>
/// DD0001 reads <c>[ArchLayer]</c> out of a *referenced assembly's* metadata, so a source-only test
/// would be testing something the rule does not do. This harness compiles each referenced project
/// for real - generator and all, so the attribute is emitted the way a build emits it - and hands
/// the resulting image over as a <see cref="MetadataReference"/>.
/// </remarks>
internal static class RuleHarness
{
    /// <summary>A project to compile and reference.</summary>
    internal sealed class Referenced
    {
        internal Referenced(string assemblyName, int? archLayer, string source = "internal sealed class Marker { }", bool referenceAssembly = false)
        {
            AssemblyName = assemblyName;
            ArchLayer = archLayer;
            Source = source;
            ReferenceAssembly = referenceAssembly;
        }

        /// <summary>
        /// Emit a reference assembly, as a real build references: private, private protected and
        /// internal members are not in it, so a consumer's compilation never imports them.
        /// </summary>
        internal bool ReferenceAssembly { get; }

        internal string AssemblyName { get; }

        /// <summary>Null means the project declares no layer, which DD0001 treats as an error to reference.</summary>
        internal int? ArchLayer { get; }

        internal string Source { get; }
    }

    /// <summary>
    /// Compiles <paramref name="references"/> to real images, then runs <paramref name="analyzer"/>
    /// over a compilation that references them.
    /// </summary>
    internal static ImmutableArray<Diagnostic> Run(
        DiagnosticAnalyzer analyzer,
        string source,
        string assemblyName = "Sample.Layer1",
        string? archFamily = null,
        int? archLayer = null,
        bool compositionRoot = false,
        string? contractTypeAssemblies = null,
        IEnumerable<Referenced>? references = null,
        Dictionary<string, string>? editorConfig = null,
        bool actFacts = false)
    {
        List<MetadataReference> metadata = new List<MetadataReference>(PlatformReferences());

        foreach (Referenced reference in references ?? Array.Empty<Referenced>())
        {
            metadata.Add(Build(reference));
        }

        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName,
            new[] { CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest)) },
            metadata,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        Dictionary<string, string> options = new Dictionary<string, string>(StringComparer.Ordinal);
        if (archFamily is not null)
        {
            options["build_property.ArchFamily"] = archFamily;
        }

        if (archLayer is int layer)
        {
            options["build_property.ArchLayer"] = layer.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        if (compositionRoot)
        {
            options["build_property.ArchCompositionRoot"] = "true";
        }

        if (contractTypeAssemblies is not null)
        {
            options["build_property.ArchContractTypeAssemblies"] = contractTypeAssemblies;
        }

        // .editorconfig options arrive through the same provider as MSBuild properties, without
        // the build_property prefix.
        foreach (KeyValuePair<string, string> entry in editorConfig ?? new Dictionary<string, string>(StringComparer.Ordinal))
        {
            options[entry.Key] = entry.Value;
        }

        CompilationWithAnalyzers withAnalyzers = compilation.WithAnalyzers(
            ImmutableArray.Create(analyzer),
            new AnalyzerOptions(
                ImmutableArray<AdditionalText>.Empty,
                new GlobalOptionsProvider(options)));

        ImmutableArray<Diagnostic> diagnostics = WithoutActFacts(
            withAnalyzers.GetAnalyzerDiagnosticsAsync(CancellationToken.None).GetAwaiter().GetResult(),
            actFacts);

        // A test that silently compiled broken source would pass for the wrong reason.
        ImmutableArray<Diagnostic> compileErrors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();

        if (!compileErrors.IsEmpty)
        {
            throw new InvalidOperationException(
                "The test source did not compile:" + Environment.NewLine
                + string.Join(Environment.NewLine, compileErrors.Select(d => d.ToString())));
        }

        return diagnostics;
    }

    /// <summary>
    /// Runs a rule over a compilation somebody else built - in practice, one the generator has
    /// already run over.
    /// </summary>
    /// <remarks>
    /// DD0007 is about the difference between a type the generator emitted and a type that merely
    /// looks like one, so its tests have to start from a real generator run. Building the
    /// compilation by hand here would test the analyzer against the harness's idea of generated
    /// code rather than against the generator's.
    /// </remarks>
    /// <param name="fileOptions">
    /// .editorconfig options by tree path, as a section covering that file would supply them.
    /// </param>
    internal static ImmutableArray<Diagnostic> RunOn(
        DiagnosticAnalyzer analyzer,
        Compilation compilation,
        Dictionary<string, string>? analyzerConfig = null,
        bool allowCompileErrors = false,
        Dictionary<string, Dictionary<string, string>>? fileOptions = null,
        bool actFacts = false)
    {
        CompilationWithAnalyzers withAnalyzers = compilation.WithAnalyzers(
            ImmutableArray.Create(analyzer),
            new AnalyzerOptions(
                ImmutableArray<AdditionalText>.Empty,
                new GlobalOptionsProvider(analyzerConfig ?? new Dictionary<string, string>(StringComparer.Ordinal), fileOptions)));

        // One case is about a citation the compiler rejects on its own, so that test opts out of
        // the guard rather than the guard being dropped for every other one.
        ImmutableArray<Diagnostic> compileErrors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();

        if (!allowCompileErrors && !compileErrors.IsEmpty)
        {
            throw new InvalidOperationException(
                "The test source did not compile:" + Environment.NewLine
                + string.Join(Environment.NewLine, compileErrors.Select(d => d.ToString())));
        }

        return WithoutActFacts(
            withAnalyzers.GetAnalyzerDiagnosticsAsync(CancellationToken.None).GetAwaiter().GetResult(),
            actFacts);
    }

    /// <summary>
    /// Leaves out DD0032, the count an act rule says once per assembly, unless the test is about it.
    /// </summary>
    /// <remarks>
    /// <c>MeasuredRules.RulesReportTheActFacts</c>. Every act rule says it in every compilation that
    /// declares acts, so a test of what a rule finds would otherwise assert on it each time.
    /// </remarks>
    private static ImmutableArray<Diagnostic> WithoutActFacts(ImmutableArray<Diagnostic> diagnostics, bool keep) =>
        keep ? diagnostics : diagnostics.Where(diagnostic => diagnostic.Id != "DD0032").ToImmutableArray();

    /// <summary>
    /// Compiles a referenced project the way a build would, so its <c>[ArchLayer]</c> is in metadata.
    /// </summary>
    internal static MetadataReference BuildReference(Referenced reference) => Build(reference);

    private static MetadataReference Build(Referenced reference)
    {
        List<SyntaxTree> trees = new List<SyntaxTree>
        {
            CSharpSyntaxTree.ParseText(reference.Source, new CSharpParseOptions(LanguageVersion.Latest)),
        };

        // The generator emits the attribute from the MSBuild property, into its own file. Doing the
        // same here keeps the test honest - an assembly attribute has to precede every other
        // declaration in its file, which is exactly why the generator gives it a file of its own.
        if (reference.ArchLayer is int layer)
        {
            trees.Add(CSharpSyntaxTree.ParseText(ArchLayerAttributeSource(layer), new CSharpParseOptions(LanguageVersion.Latest)));
        }

        CSharpCompilation compilation = CSharpCompilation.Create(
            reference.AssemblyName,
            trees,
            PlatformReferences(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using MemoryStream stream = new MemoryStream();
        Microsoft.CodeAnalysis.Emit.EmitResult result = reference.ReferenceAssembly
            ? compilation.Emit(stream, options: new Microsoft.CodeAnalysis.Emit.EmitOptions(metadataOnly: true, includePrivateMembers: false))
            : compilation.Emit(stream);

        if (!result.Success)
        {
            throw new InvalidOperationException(
                "The referenced assembly '" + reference.AssemblyName + "' did not compile:" + Environment.NewLine
                + string.Join(Environment.NewLine, result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString())));
        }

        stream.Position = 0;
        return MetadataReference.CreateFromStream(stream);
    }

    /// <summary>
    /// The attribute exactly as the generator emits it, so the rule is tested against what it will
    /// actually meet: an <c>internal</c> attribute class, private to each assembly, matched by name.
    /// </summary>
    private static string ArchLayerAttributeSource(int layer) =>
        "[assembly: global::DecisionDriven.ArchLayer(" + layer.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")]"
        + Environment.NewLine
        + "namespace DecisionDriven { internal sealed class ArchLayerAttribute : global::System.Attribute { "
        + "public ArchLayerAttribute(int layer) { Layer = layer; } public int Layer { get; } } }";

    internal static IEnumerable<MetadataReference> PlatformReferences()
    {
        string trusted = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;

        foreach (string path in trusted.Split(Path.PathSeparator))
        {
            if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                yield return MetadataReference.CreateFromFile(path);
            }
        }
    }

    /// <summary>
    /// Runs <typeparamref name="TAnalyzer"/> with its MSBuild properties read from an analyzer
    /// config file, by Roslyn's own config parser, and verifies exactly <paramref name="expected"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the path a build takes: <c>CompilerVisibleProperty</c> writes each property as a
    /// <c>build_property.&lt;Name&gt; = &lt;value&gt;</c> line into the generated
    /// <c>.GeneratedMSBuildEditorConfig.editorconfig</c>, a global config, and the compiler parses
    /// that file. The parser has opinions about the value - it reads <c>;</c> and <c>#</c> as the
    /// start of a comment - that a dictionary handed straight to the analyzer never has, so a
    /// property whose value is a list is tested here as well as through <see cref="Run"/>.
    /// </para>
    /// <para>
    /// <paramref name="buildProperties"/> are the MSBuild properties as a project sets them. They
    /// are written as the package's props and targets have the build write them (see
    /// <see cref="AsTheBuildWritesThem"/>), then parsed by the compiler's parser. Mark the expected
    /// locations in <paramref name="source"/> as <c>{|#0:...|}</c>.
    /// </para>
    /// </remarks>
    internal static Task VerifyThroughAnalyzerConfigAsync<TAnalyzer>(
        string source,
        IEnumerable<KeyValuePair<string, string>> buildProperties,
        IEnumerable<Referenced> references,
        params DiagnosticResult[] expected)
        where TAnalyzer : DiagnosticAnalyzer, new() =>
        VerifyThroughAnalyzerConfigAsync<TAnalyzer>(source, sourcePath: null, buildProperties, references, expected);

    /// <summary>
    /// <see cref="VerifyThroughAnalyzerConfigAsync{TAnalyzer}(string, IEnumerable{KeyValuePair{string, string}}, IEnumerable{Referenced}, DiagnosticResult[])"/>
    /// with the source at <paramref name="sourcePath"/>, for a rule that reads where a file is.
    /// </summary>
    internal static Task VerifyThroughAnalyzerConfigAsync<TAnalyzer>(
        string source,
        string? sourcePath,
        IEnumerable<KeyValuePair<string, string>> buildProperties,
        IEnumerable<Referenced> references,
        params DiagnosticResult[] expected)
        where TAnalyzer : DiagnosticAnalyzer, new()
    {
        CSharpAnalyzerTest<TAnalyzer, DefaultVerifier> test = new()
        {
            // The referenced projects are built against this runtime's own assemblies, so the test
            // compilation is too, rather than against a reference pack that would disagree with them.
            ReferenceAssemblies = new ReferenceAssemblies("platform"),
        };

        if (sourcePath is null)
        {
            test.TestCode = source;
        }
        else
        {
            test.TestState.Sources.Add((sourcePath, source));
        }

        test.TestState.AdditionalReferences.AddRange(PlatformReferences());
        foreach (Referenced reference in references)
        {
            test.TestState.AdditionalReferences.Add(Build(reference));
        }

        test.TestState.AnalyzerConfigFiles.Add((
            "/.globalconfig",
            "is_global = true" + Environment.NewLine
                + string.Concat(AsTheBuildWritesThem(buildProperties).Select(static property =>
                    "build_property." + property.Key + " = " + property.Value + Environment.NewLine))));

        // DD0032 is left out here as in Run: these tests are about what a rule finds.
        test.DisabledDiagnostics.Add("DD0032");
        test.ExpectedDiagnostics.AddRange(expected);

        return test.RunAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// The <c>build_property</c> entries a build writes for a project's MSBuild properties, with what
    /// <c>DecisionDriven.Analyzers.props</c> and <c>.targets</c> do to them on the way.
    /// </summary>
    /// <remarks>
    /// <c>ArchContractTypeAssemblies</c> is not visible itself: the targets rewrite its <c>;</c> to
    /// <c>,</c> into <c>_DecisionDrivenArchContractTypeAssemblies</c>, which is. The lists the act
    /// rules read (<c>ArchWritingMembers</c>, <c>ArchTransactionStarts</c>, <c>ArchObservabilityTypes</c>,
    /// <c>ArchToleranceTypes</c>) go the same way. Keep this in step
    /// with those two files. This is the unit test of the rewrite; the samples job is its
    /// integration test, against the nupkg (<c>samples/Consumer/Sample.Layer2</c> sets a two-entry list).
    /// </remarks>
    private static IEnumerable<KeyValuePair<string, string>> AsTheBuildWritesThem(IEnumerable<KeyValuePair<string, string>> properties)
    {
        foreach (KeyValuePair<string, string> property in properties)
        {
            yield return property.Key is "ArchContractTypeAssemblies" or "ArchWritingMembers" or "ArchTransactionStarts" or "ArchObservabilityTypes" or "ArchToleranceTypes"
                ? new KeyValuePair<string, string>("_DecisionDriven" + property.Key, property.Value.Replace(';', ','))
                : property;
        }
    }

    /// <summary>The MSBuild properties a rule reads, as an options provider.</summary>
    /// <remarks>
    /// A dictionary handed to the analyzer as it is: it bypasses the analyzer config parser a build
    /// puts every <c>CompilerVisibleProperty</c> through, which reads <c>;</c> as the start of a
    /// comment. A property whose value is a list must also be tested through an analyzer config
    /// file, with <see cref="VerifyThroughAnalyzerConfigAsync{TAnalyzer}"/>.
    /// </remarks>
    internal static AnalyzerConfigOptionsProvider OptionsFor(Dictionary<string, string> values) => new GlobalOptionsProvider(values);

    private sealed class GlobalOptionsProvider : AnalyzerConfigOptionsProvider
    {
        private readonly Dictionary<string, Dictionary<string, string>>? fileOptions;

        internal GlobalOptionsProvider(
            Dictionary<string, string> values,
            Dictionary<string, Dictionary<string, string>>? fileOptions = null)
        {
            GlobalOptions = new Options(values);
            this.fileOptions = fileOptions;
        }

        public override AnalyzerConfigOptions GlobalOptions { get; }

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) =>
            new Options(fileOptions is not null && fileOptions.TryGetValue(tree.FilePath, out Dictionary<string, string>? values)
                ? values
                : new Dictionary<string, string>(StringComparer.Ordinal));

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => new Options(new Dictionary<string, string>(StringComparer.Ordinal));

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
