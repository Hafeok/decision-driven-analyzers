# DecisionDriven.Analyzers

Roslyn analyzers that make every public contract, model type and accepted exception cite a decision
the compiler can see. A citation is a type reference rather than a comment or an issue number, so
code cannot exist without a decision behind it, and release code cannot cite a decision no human has
accepted: an unaccepted decision is generated as obsolete, and a build with warnings as errors will
not ship it.

## The model

- A **decision set** becomes a generated static class; a **decision** becomes a nested static class
  named by its key.
- Code cites one with `[Contract(typeof(<Set>.<Key>))]`, `[DomainModel(...)]`, `[HotPath(...)]`, or
  `[DesignDecision(typeof(<Set>.<Key>), Scope = …)]` to accept a violation.
- `[assembly: Acts("<namespace>", typeof(<Set>.<Key>))]` declares where a project's acts are, and
  `[assembly: ActResult(typeof(Result<>), typeof(<Set>.<Key>))]` declares the type an act returns to
  say how it ended. Both are checked by DD0007.
- `[Memoized]` on a private field of a model class cites nothing: it says the field caches a pure
  computation, and DD0019 checks that it does rather than reporting the write. Three forms are
  accepted: a value filled once, a `ConcurrentDictionary` filled by `GetOrAdd`, and a `HashSet` or
  `Dictionary` built in a local and published once.
- `[assembly: ArchLayer(n)]` is generated from an MSBuild property and read back out of metadata, so
  layering is checked across package references as well as project references.
- A decision with no unrevoked acceptance of its tip version is `[Obsolete(error: false)]`: citing
  it is **CS0618**, a warning.
- A revoked decision with no successor is `[Obsolete(error: true)]`: citing it is **CS0619**, an
  error. Supersession is neither — the key carries to the successor and the code keeps compiling.

```csharp
using DecisionDriven;
using DecisionDriven.Ledger.Catalog;

[Contract(typeof(CatalogShape.ProductLookupContract), Role = "catalog read side")]
public interface IProductLookup
{
    Product? Find(ProductId id);
}
```

cites this, in `docs/decisions/catalog-shape.md`:

```yaml
---
set: catalog-shape
namespace: catalog
decisions:
  - key: ProductLookupContract
    statement: "The catalog's read side is one contract, and it is narrow"
    accepted-by: mailto:someone@example.com
    accepted-at: 2026-01-14T09:00:00Z
---
```

Remove the `accepted-by` and the same code still compiles, with a warning on every citation. That is
the whole mechanism.

## Quick start

**Declare `[DomainModel]` before adding `[Contract]`.** A contract may name the framework, the
assemblies in `ArchContractTypeAssemblies`, other contracts, and this assembly's declared model —
and nothing else. An assembly that has not said which of its namespaces are the model has answered
that question for none of them, so the first `[Contract]` you add reports every type in its
signatures at once (DD0010). One assembly-level line ahead of time is the difference:

```csharp
[assembly: DomainModel("Consumer.Model", typeof(CatalogShape.ModelNamespace))]
```

A prefix takes in every namespace under it. When the model is the assembly's root namespace and a
namespace below it is not model, say `IncludeSubNamespaces = false` and only the named namespace
is model.

```xml
<ItemGroup>
  <PackageReference Include="DecisionDriven.Analyzers" Version="0.1.0-*"
                    PrivateAssets="all" IncludeAssets="analyzers;build" />
</ItemGroup>

<PropertyGroup>
  <ArchFamily>Sample</ArchFamily>
  <ArchLayer>1</ArchLayer>
  <ArchCompositionRoot>false</ArchCompositionRoot>
  <ArchContractTypeAssemblies>Sample.Contracts</ArchContractTypeAssemblies>
  <DdLedgerDirectory>$(MSBuildThisFileDirectory)../../docs/decisions</DdLedgerDirectory>
</PropertyGroup>
```

`PrivateAssets="all"` is not optional: the package is development-time only and never appears in a
consumer's runtime output, nor flows on to a project that references this one.
`IncludeAssets="analyzers;build"` names the only two asset groups the package has, the analyzers and
the props and targets that configure them, so nothing else can be taken from it
(`TwoPackages.DevelopmentTimeOnly`). The four `Arch*` properties are the whole configuration surface — adopting
a rule never means changing analyzer code.

Write one decision set file, then `dotnet build`. With no decisions the analyzers load and say
nothing; with a decision set, the types become citable.

### Where the decisions come from

`DdLedgerDirectory` is a shortcut for `AdditionalFiles`. The package's `.targets`, imported after the
project body, turns it into two globs:

```xml
<AdditionalFiles Include="$(DdLedgerDirectory)/*.md" DdLedger="decision-set" />
<AdditionalFiles Include="$(DdLedgerDirectory)/*.nt" DdLedger="ledger-export" />
```

- **The default is per project**: `$(MSBuildProjectDirectory)/docs/decisions`. A solution with one
  ledger at its root sets the property once, in a `Directory.Build.props`, as the quick start does;
  otherwise every project looks for its own `docs/decisions/`, finds none, and nothing is read and
  nothing is reported.
- **The globs are not recursive.** Only the files directly in the directory are passed in.
- **Every `*.md` in the directory is passed in.** A file with no front matter contributes nothing,
  which is why a `README.md` beside the set files is harmless.
- **An empty value is the default**, not "off": MSBuild cannot tell a property set to empty from one
  never set. A directory that does not exist adds nothing.

A ledger that is not one flat directory adds the files itself, with the metadata the generator reads.
The metadata, not the extension, is what makes a file a decision set:

```xml
<ItemGroup>
  <AdditionalFiles Include="../ledger/**/*.md" DdLedger="decision-set" />
  <AdditionalFiles Include="../ledger/export.nt" DdLedger="ledger-export" />
</ItemGroup>
```

Both forms can be used together, but keep the hand-written items outside `DdLedgerDirectory`: a set
file added twice claims each of its keys twice, which is `DDGEN0001`.

### The decision set format

Until the ledger can export, a markdown file with YAML front matter carries the decisions. This is
the interim form and is deleted once `decision export` exists.

```yaml
---
set: <kebab-case set id>          # becomes the PascalCase static class name
namespace: <ledger namespace>     # becomes DecisionDriven.Ledger.<PascalCase>
decisions:
  - key: <PascalCase, ^[A-Z][A-Za-z0-9]{0,63}$>
    statement: "<one line>"
    accepted-by: mailto:<identity>   # optional; absent = unaccepted = Obsolete(error: false)
    accepted-at: <xsd:dateTime>      # required with accepted-by
    revoked-at: <xsd:dateTime>       # optional; present = Obsolete(error: true)
---
```

Set ids are lowercase alphanumerics, dashes and dots. Keys are unique per namespace across all set
files; a key claimed twice is `DDGEN0001`. A key may not repeat its set's class name, or be
`SetId`, which the generated set class already declares (`DDGEN0005`).

The N-Triples path is implemented and has no producer yet: a file tagged
`DdLedger="ledger-export"` is read as the ledger's export, and nothing emits one today. See
[the ledger seam](https://github.com/Hafeok/decision-driven-analyzers/blob/main/README.md#the-ledger-seam).

## Rules

| Id | Tier | Rule | Status |
| --- | --- | --- | --- |
| [DD0001](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0001.md) | 1 | A reference within a family points strictly downward | shipped |
| [DD0002](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0002.md) | 1 | Every `InternalsVisibleTo` target is a test assembly | shipped |
| [DD0003](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0003.md) | 1 | Services are resolved only in the composition root | shipped |
| [DD0004](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0004.md) | 1 | No mutable static state, including the static registry | shipped |
| [DD0005](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0005.md) | 1 | No grab-bag name on an assembly or a namespace | shipped |
| [DD0006](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0006.md) | 1 | Public types live under the assembly's root namespace | shipped |
| [DD0007](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0007.md) | 1 | A cited decision is a generated type, and required named arguments are present | shipped |
| [DD0008](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0008.md) | 1 | No `#pragma warning disable`, `[SuppressMessage]` or severity downgrade for a DD rule | shipped |
| [DD0009](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0009.md) | 1 | Every public interface, abstract class and delegate carries `[Contract]` | shipped |
| [DD0010](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0010.md) | 1 | Contract signatures use only the allowed type vocabulary | shipped |
| [DD0011](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0011.md) | 1 | Contract parameters are data, not ad-hoc collaborators | shipped |
| [DD0012](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0012.md) | 1 | No `NotSupportedException` from an implemented contract member | shipped |
| [DD0013](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0013.md) | 1 | No naked primitives on model and contract surfaces | shipped |
| [DD0014](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0014.md) | 1 | A wrapper around one primitive is a readonly struct with value equality | shipped |
| [DD0015](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0015.md) | 1 | No implicit conversions to or from a banned primitive | shipped |
| [DD0016](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0016.md) | 2 | A `bool` parameter on a contract is a warning; prefer an enum | shipped |
| [DD0017](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0017.md) | 2 | A type switch over an open hierarchy is a warning | shipped |
| [DD0018](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0018.md) | 1 | No `NotImplementedException` outside tests | shipped |
| [DD0019](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0019.md) | 1 | Public domain model types are immutable; `[Memoized]` fields (a value, a per-key cache, a published-once collection) are verified | shipped |
| [DD0020](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0020.md) | 1 | No `dynamic` in a project with `ArchLayer` set | shipped |
| [DD0022](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0022.md) | 1 | A namespace declaration names the root namespace and the file's folder | shipped |
| [DD0023](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0023.md) | 1 | The namespaces of a project with `ArchLayer` set form a DAG | shipped |
| [DD0024](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0024.md) | 1 | An act returns what it changed: no `out` or `ref`, no write through a parameter, no unreturned write to its own state | unreleased |
| [DD0025](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0025.md) | 1 | An act that throws, or writes and returns a value, returns a declared `[ActResult]` type saying how it ended | unreleased |
| [DD0026](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0026.md) | 2 | An act writes one thing; writes inside one transaction count as one; a type whose acts write different things is reported once | unreleased |
| [DD0027](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0027.md) | 2 | An act that writes a thing does not carry observability or tolerance inline; a type that wraps an act is where they belong | unreleased |
| [DD0028](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0028.md) | 2 | A transaction reaches one store: a write to anything else inside it cannot be reverted with it | unreleased |
| [DD0029](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0029.md) | measured | A site a measure counts, at the severity the governing tolerance gives it | unreleased |
| [DD0030](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0030.md) | measured | An assembly whose measure is outside the tolerance an accepted decision set | unreleased |
| [DD0031](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0031.md) | measured | An accepted tolerance on a measure the build has no current facts for | unreleased |
| [DD0032](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0032.md) | measured | What the act rules counted in this assembly, for the facts command | unreleased |
| [DDBUILD0001](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DDBUILD0001.md) | 1 | The Roslyn pin matches the floor the analyzers declare | shipped |
| [DDBUILD0002](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DDBUILD0002.md) | 1 | The package carries its code-fixes assembly | shipped |
| [DDGEN0001-0007](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/ledger-input.md) | — | The decision input is well formed | shipped |

Id families: `DD` for Roslyn analyzers, `DDBUILD` for build-target checks, `DDGEN` for generator
diagnostics.

Generated code is not checked (`RuleTiers.GeneratedCodeIsExempt`): source-generator output, files
named `*.g.cs`, `*.generated.cs` or `*.designer.cs`, what build tasks write to `obj/`, and a
package's content files compiled from the NuGet package root. It carries its author's decisions
rather than yours. Everything else that asks the compiler to treat
code as generated - an `<auto-generated/>` header in a hand-written file, `[GeneratedCode]` on a
hand-written symbol, `generated_code = true` in `.editorconfig` - is a suppression, and DD0008
reports it, as it reports a pragma wherever one is.

### Decisions

Every rule, attribute and tool here is a decision in [`docs/decisions/`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/decisions), one set per file,
all unaccepted (see [Status](#status)).

| Set | Decides |
| --- | --- |
| [`rule-tiers`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/decisions/rule-tiers.md) | What a rule is, its tier, what it ships with, and what it does not look at |
| [`two-packages`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/decisions/two-packages.md) | This package and a product package: ids, configuration, code fixes, development-time only |
| [`build-time-dependencies`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/decisions/build-time-dependencies.md) | The Roslyn pin, the test harness, versions from git tags |
| [`decisions-as-types`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/decisions/decisions-as-types.md) | The ledger as source, the generator as read model, citations as type references |
| [`diagnostic-messages`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/decisions/diagnostic-messages.md) | The finding, `Decide:` with both paths, and the guard sentence |
| [`stable-dependency-rules`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/decisions/stable-dependency-rules.md) | Layers, `InternalsVisibleTo`, service location, `dynamic`, namespace cycles (DD0001-DD0003, DD0020, DD0023) |
| [`static-state`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/decisions/static-state.md) | No mutable static state (DD0004) |
| [`names-and-namespaces`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/decisions/names-and-namespaces.md) | Grab-bag names, root namespaces and folders (DD0005, DD0006, DD0022) |
| [`contracts`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/decisions/contracts.md) | `[Contract]`, its vocabulary and its parameters (DD0009-DD0012) |
| [`primitive-free-surfaces`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/decisions/primitive-free-surfaces.md) | Wrappers instead of naked primitives, and flag arguments (DD0013-DD0016) |
| [`hierarchies`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/decisions/hierarchies.md) | Closed hierarchies and stubs (DD0017, DD0018) |
| [`immutable-model`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/decisions/immutable-model.md) | An immutable domain model, with builders as the escape hatch (DD0019) |
| [`whole-graph-report`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/decisions/whole-graph-report.md) | What `DecisionDriven.Report` computes, and that none of it gates |
| [`acts`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/decisions/acts.md) | An act writes one thing and returns it; concerns and transactions around it (DD0024 to DD0028) |
| [`measured-rules`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/decisions/measured-rules.md) | Severity from an accepted tolerance, and whole-graph facts through the compiler (DD0029 to DD0032) |
| [`release-process`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/decisions/release-process.md) | A published package is the tested package, and a tag publishes only through the checks |

Whole-graph metrics — instability, abstractness, contract divergence, LCOM4 — are not rules. They
belong to `DecisionDriven.Report`, and nothing gates on them until a decision names a threshold and
the baseline it was measured against. See
[`docs/report.md`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/report.md).

```
dotnet tool install --global DecisionDriven.Report --prerelease
decisiondriven-report --assembly <bin-dir> --since origin/main
```

The same tool writes the facts the measured rules read, DD0029 to DD0031. That is how a
whole-graph measure reaches the compiler, and it gates only where an accepted decision sets a
tolerance on it. See
[`docs/rules/facts-input.md`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/facts-input.md).

```
decisiondriven-report facts --assembly <bin-dir> --out artifacts/decision-driven.ddfacts
```

It also proposes which methods are acts, for a person to read and declare. See
[`docs/rules/acts-input.md`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/acts-input.md).
What the act measures cannot read from an assembly, a solution declares: its stores and
integrations, its slices and the numbers of the tolerance arithmetic. See
[`docs/rules/declarations-input.md`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/declarations-input.md).

```
decisiondriven-report acts --assembly <bin-dir> --out artifacts/acts
```

## Diagnostics

Every message has the same shape:

```
<what was found>. Decide: <design-change path> | <documented-exception path>. <guard>
```

The messages are long by analyzer standards, deliberately. A description and a help link are
IDE-only; whoever reads `dotnet build` output — a person or an agent — sees the id and the message
and nothing else. A message that said only what was wrong would make the shortest path to green
"add the attribute it mentions", which is what the guard sentence exists to stop.

### Applying fixes

`dotnet build` never runs a code fix. From a terminal:

```
dotnet format analyzers --diagnostics DD0002
```

Two kinds are offered. The design-change fix exists only where it is mechanical, and it reaches
green. The documented-exception fix inserts

```csharp
[DesignDecision(typeof(____.____), Scope = ExceptionScope.____)]
```

which does not compile. That is the point: the build stays red with one remaining error naming
exactly what is missing, and no fix reaches green without either a design change or a filed,
accepted decision.

## The ledger seam

Decisions live in a Decision Ledger. The generator is a read model over its export and never a
second source of truth.

**Today** it reads markdown set files, tagged `DdLedger="decision-set"` on `AdditionalFiles`, in the
format above.

**When `decision-cli` can export**, it reads N-Triples tagged `DdLedger="ledger-export"` —
`ledger:Decision`, `ledger:DecisionVersion`, `ledger:Acceptance` and `ledger:Revocation` nodes,
with acceptance decided by `ledger:signsVersion` naming the tip and no revocation of it. That reader is implemented and
untested against a real export, because none exists.

[`docs/rules/ledger-input.md`](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/ledger-input.md) records exactly what is read, and three
open items where the generator's behaviour is waiting on the format rather than settled — chiefly
that the ledger has no decision-level retirement, so a revoked decision can currently only be
expressed in the interim form.

## Status

**Pre-release.** Prereleases are published to nuget.org under the `decision-driven-design`
organisation; see the [changelog](https://github.com/Hafeok/decision-driven-analyzers/blob/main/CHANGELOG.md)
for what each one carries. Versions are `0.x` and the public surface may change without ceremony
until `1.0`.

Every decision in this repository's own `docs/decisions/` is **unaccepted**, and will stay that way
until a human with the authority accepts it in the ledger — that is the point of the mechanism, not
an oversight. For a consumer it means: citing any of them produces CS0618 on every citation, so they
are usable on a branch and will not ship under `TreatWarningsAsErrors`. Your own decisions, in your
own ledger, are yours to accept.

Versions come from git tags via MinVer. A `v*` tag is a release; every other build of the trunk is a
prerelease.

Licensed under [MPL-2.0](https://github.com/Hafeok/decision-driven-analyzers/blob/main/LICENSE). Contributions are under the DCO — sign off with `git commit -s`;
there is no CLA. See [CONTRIBUTING.md](https://github.com/Hafeok/decision-driven-analyzers/blob/main/CONTRIBUTING.md) for how to add a rule, and
[GOVERNANCE.md](https://github.com/Hafeok/decision-driven-analyzers/blob/main/GOVERNANCE.md) for who accepts a decision and why that is a human act.
