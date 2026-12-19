# DecisionDriven.Report

The tier-3 half of `RuleTiers.ThreeTiers`: what a single compilation cannot see. An analyzer runs on
one project at a time; instability is a property of the whole reference graph, a contract's
divergence is about every caller in every assembly, and when a citation was written is a fact about
the repository's history. This tool reads all three.

It is a report. `WholeGraphReport.NothingGatesUntilBaselineDecision`: the exit code says whether a
report could be produced, never what it found. A metric becomes a gate only by a decision that names
its threshold and the baseline it was measured against.

```
decisiondriven-report --assembly <file-or-directory> [--assembly ...]
                      [--repo <dir>] [--ledger <dir>] [--since <ref>] [--out <dir>]
```

| Option | Default | |
| --- | --- | --- |
| `--assembly` | — | A built assembly, or a directory whose `*.dll` are read. Repeatable. Duplicates by name are read once. |
| `--repo` | `.` | The repository root, for git history. |
| `--ledger` | `docs/decisions` | The ledger directory, relative to the repository. `*.md` set files and `*.nt` exports are both read. |
| `--since` | — | A ref. Decisions first cited in a commit not reachable from it are listed as newly cited. |
| `--out` | `artifacts/report` | Where `report.md` and `citations.nt` are written. |

With no arguments, or with `--version`, it prints its version. Exit codes: `0` a report, `1` inputs
that could not be read, `2` a command line that could not be parsed.

Assemblies are read as metadata through `System.Reflection.Metadata` and never loaded, so the tool
needs none of a consumer's dependencies. The portable PDB, embedded or beside the assembly, is how a
citing symbol is traced to its source file.

## Layers

Per assembly that declares `[ArchLayer]`: afferent coupling (Ca), efferent coupling (Ce),
instability `I = Ce / (Ca + Ce)`, abstractness `A`, and distance from the main sequence
`D = |A + I − 1|`.

- Coupling is counted between the layered assemblies given, from the assembly references their
  metadata carries. The compiler writes a reference only for an assembly whose types are used, so an
  unused project reference does not count.
- Abstractness is interfaces and non-static abstract classes over all types somebody wrote. The
  generator's marker attributes and decision types, compiler-generated types and embedded attributes
  are excluded; counting them would make every assembly's abstractness a measure of the generator.
- An assembly is marked when something at a higher layer is more stable than it. DD0001 guarantees
  references point down; this is the check that the layers are the right ones.

## Contracts

Per `[Contract]` interface: its members, its implementers across every assembly given, and which
members each calling type uses. `Contracts.MemberCountIsReport`: member count alone measures the
wrong thing, so the report shows what each caller takes of what the contract offers. A call inside a
lambda is credited to the type that wrote the lambda, not to its compiler-generated closure.

## Model cohesion

LCOM4 for each type in a `[DomainModel]` namespace. Published variants of LCOM4 differ exactly
where a C# type has the most members, on accessors, constructors and what the compiler writes, so a
number from another tool is not this number. This is the definition the report computes:

- **Nodes** are the type's own methods, except constructors, property and event accessors, and
  members the compiler writes (a record's equality, printing and deconstruction).
- **Edges** join two nodes when both touch a field the type declares, or when one calls the other.
- **Accessors are bridges, not nodes.** A method that calls an accessor counts as touching the fields
  that accessor touches directly: for an auto-property, its backing field.
- **LCOM4** is the number of connected components. One is a type with one responsibility; two or
  more is a type whose methods split into groups that share nothing.
- A type left with no nodes is data and has no row.

Accessors are bridges because, counted as nodes, every property would be its own component, and a
plain `record Quad(int A, int B)` would score two on exactly the types a `[DomainModel]` namespace is
full of. Compiler-written members are left out because they touch every field by construction, and
would join any type into one component.

## Namespace shape

Per assembly: how many namespaces it has, and for each namespace its public and total type counts,
largest first. The Markdown summary names the largest namespace of each assembly.
`WholeGraphReport.NamespaceShapeInReport`.

- **A type counts** when somebody wrote it, as in the abstractness measure above: the generator's
  marker attributes and decision types, compiler-generated types and embedded attributes are left
  out.
- **A nested type counts in the namespace of its outermost containing type**, which is the node
  DD0023 attributes it to.
- **Public** means visible outside the assembly: a public top-level type, or a nested type that is
  public at every level.
- **The global namespace** is shown as `(global)`.

No rule requires a minimum number of namespaces or a minimum depth
(`NamesAndNamespaces.NamespaceDepthNotRequired`), and no rule caps a namespace's size
(`NamesAndNamespaces.CohesionMetricsAreReport`). DD0022 and DD0023 check that the structure present
is real; this section is where a namespace holding several concepts becomes visible. A consumer that
wants a cap writes its own decision naming the threshold and the baseline it was measured against.

## Citations

One per symbol carrying `[Contract]`, `[DomainModel]`, `[HotPath]` or `[DesignDecision]`, emitted to
`citations.nt` as a `ledger:Citation` with `ledger:ofDecision`, `ledger:citesVersion`,
`ledger:symbol` (the documentation-comment id — `N:` and the namespace for `[DomainModel]`),
`ledger:attribute`, `ledger:exceptionScope` and `prov:wasGeneratedBy` the introducing commit.

- **The cited decision** is read from the generated type's `Id`, `Key` and `Namespace` constants, the
  identity the compiler checked, rather than re-derived from names.
- **The introducing commit** is the oldest commit that changed how often the cited key appears in
  the symbol's source file (`git log -S`), falling back to the first commit that touched the file.
  An interface has no method bodies and so no sequence points; its file comes from the
  `TypeDefinitionDocuments` record the compiler writes for exactly that case. With no file at all,
  the key is searched for across the repository outside the ledger directory.
- **The version it cites** is the decision's tip as the ledger stood at that commit, read from the
  commit rather than the working tree. `DecisionsAsTypes.CitationVersionDerivedNotWritten`: this is
  where a citation's version comes from, because writing it in source would restate a ledger fact
  and go stale.

The Markdown summary lists decisions nothing cites, citations of a version that is no longer the
tip, decisions newly cited since `--since`, and citations that could not be dated. The assumptions
the projection makes about the ledger format are in
[`docs/rules/ledger-input.md`](rules/ledger-input.md#what-the-report-writes-back).

## Facts for the measured rules

`decisiondriven-report facts` writes what the measured rules read: values the compiler then reports
at the symbols they are about, with a severity that comes from a decision's tolerance
(`MeasuredRules.FactsComeFromBuiltAssemblies`). Nothing above this section gates. A measure in the
facts gates exactly where an accepted decision says it does, which is the threshold decision
`WholeGraphReport.NothingGatesUntilBaselineDecision` asks for. The command, its options and the
measures it writes are in [`docs/rules/facts-input.md`](rules/facts-input.md).

## In CI

The samples job installs the tool from the run's own nupkg — the same bytes that would be
published — runs it over the conforming samples, and appends `report.md` to the job summary.
`--since` is the pull request's base, or the commit a push replaced.
