using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection.Metadata;
using DecisionDriven.Analyzers.Facts;
using DecisionDriven.Report.Metadata;

namespace DecisionDriven.Report.Facts;

/// <summary>
/// The files an assembly was compiled from, with the checksum the compiler recorded for each.
/// </summary>
/// <remarks>
/// <c>MeasuredRules.StaleFactsAreUnknown</c> and <c>MeasuredRules.FactsComeFromBuiltAssemblies</c>.
/// The portable PDB's document table holds, for every source file, the checksum the compiler
/// computed over the text it compiled and the algorithm it used. That is the same value an analyzer
/// gets from the text it is given, so the two can be compared without either side hashing a file
/// again - and without this tool reading a source file at all.
/// </remarks>
internal static class SourceRecords
{
    private static readonly Guid Sha1 = new Guid("ff1816ec-aa5e-4d10-87f7-6f4963833460");
    private static readonly Guid Sha256 = new Guid("8829d00f-11b8-4213-878b-770e8597ac16");

    /// <summary>The source records of one assembly, or none when it has no portable PDB.</summary>
    internal static IEnumerable<SourceFact> Of(LoadedAssembly assembly, string repositoryRoot)
    {
        if (assembly.Pdb is not { } pdb)
        {
            yield break;
        }

        string root = Path.GetFullPath(repositoryRoot);

        foreach (DocumentHandle handle in pdb.Documents)
        {
            Document document = pdb.GetDocument(handle);

            if (document.Name.IsNil || document.Hash.IsNil || Algorithm(pdb.GetGuid(document.HashAlgorithm)) is not { } algorithm)
            {
                continue;
            }

            string path = AsCompiled(pdb.GetString(document.Name), root);

            if (SourceFact.IsBuildOutput(path))
            {
                continue;
            }

            yield return new SourceFact(assembly.Name, algorithm, SourceFact.Hex(pdb.GetBlobBytes(document.Hash)), path);
        }
    }

    /// <summary>
    /// The path the compiler was given. A deterministic build writes <c>/_/...</c> into the PDB in
    /// place of the repository root; the analyzer sees the real path, so the root goes back on.
    /// </summary>
    internal static string AsCompiled(string documentPath, string repositoryRoot)
    {
        string normalised = SourceFact.Normalise(documentPath);

        if (normalised.StartsWith("/_/", StringComparison.Ordinal))
        {
            return SourceFact.Normalise(Path.Combine(repositoryRoot, normalised.Substring(3)));
        }

        return normalised;
    }

    /// <summary>The algorithm as the compiler's own enumeration names it.</summary>
    private static string? Algorithm(Guid id) =>
        id == Sha256 ? "Sha256"
        : id == Sha1 ? "Sha1"
        : null;
}
