# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

Rule changes are listed by diagnostic id. Adding a rule, raising a rule's default
severity, and promoting a rule from tier 2 to tier 1 are all breaking changes for a
consumer that builds with warnings as errors, and are recorded as such.

## [Unreleased]

### Added

- **Facts, and the measured rules that read them.** A host computes what one compilation cannot
  see and writes it to a facts file, which reaches the analyzers as an `AdditionalFile` with
  `DdFacts` metadata; the package passes `DdFactsFile`, by default `decision-driven.ddfacts` in the
  project's intermediate directory, when it exists. The format is in `docs/rules/facts-input.md`.
  **`DD0029`** reports each site a measure counts at its symbol, with the severity the governing
  tolerance gives it: nothing with no tolerance, a warning under an unaccepted one, an error under
  an accepted tolerance of zero, information inside an accepted tolerance, and outside it an error
  for a site new since the baseline and a warning for one that was there. **`DD0030`** reports an
  assembly once when its measure is outside an accepted tolerance. **`DD0031`** is an error when
  an accepted tolerance covers a measure the build has no facts for, or facts computed from files
  that have since changed. A site in a changed file is unknown and is not reported
  (`MeasuredRules.FactsArriveAsAnAdditionalFile`, `StaleFactsAreUnknown`,
  `SeverityComesFromTheTolerance`, `NewSitesAreErrorsOverTolerance`, `MissingFactsAreSaid`,
  `MeasuredRulesTakeTheDecisionQuestion`;
  [#157](https://github.com/Hafeok/decision-driven-analyzers/issues/157)).
- **The seam measure.** `decisiondriven-report facts` now writes `seam.excess`: what each
  interface costs as it stands, its seam plus what is left to every calling type, against the
  best nearby structure found by dropping uncalled members and splitting by caller role. The
  finding is at the interface and says the total and the structure found. `seam.uncut-interfaces`
  counts interfaces with one implementation or one caller (`MeasuredRules.SeamExcessIsMeasured`,
  `UncutInterfacesAreMeasured`;
  [#165](https://github.com/Hafeok/decision-driven-analyzers/issues/165)).
- **DD0025, DD0027, DD0032: a write outside the process is a write.** The act rules read a call
  that changes a file, the network, the response, another process, a database or a cloud service
  as a write, from the list the proposal of acts reads. An act whose only write it is is asked
  how it ended (DD0025) and about concerns carried inline (DD0027), and is counted by DD0032
  (`Acts.OutsideWritesAreWrites`;
  [#179](https://github.com/Hafeok/decision-driven-analyzers/issues/179)).
- **DD0032, and one classification for act measures and act rules.** DD0024 to DD0027 now count
  the acts they ask and the ones they find, DD0032 says the count once per measure and assembly
  as information, the package turns on the compiler's error log, and
  `decisiondriven-report facts --errorlog` writes those counts as `acts.unreturned-change`,
  `acts.unstated-outcome`, `acts.write-spread` and `acts.mixed-concern` in place of its own
  reading (`MeasuredRules.RulesReportTheActFacts`;
  [#177](https://github.com/Hafeok/decision-driven-analyzers/issues/177)).
- **Startup wiring is read, and the tolerance gap is split.** `acts.tolerance-gap` and
  `acts.unobserved` now count a retry or a record a host wires at startup: resilience handlers
  on HTTP clients, a database provider's retry, request logging and client instrumentation,
  each for the kind of write it covers. Two measures say the gap apart:
  `acts.unretried-dependency` (a dependency nothing retries) and `acts.inline-dependencies`
  (short of the target with everything retried) (`MeasuredRules.WiringIsRead`;
  [#175](https://github.com/Hafeok/decision-driven-analyzers/issues/175)).
- **A declarations file for the act measures.** `--declarations <file>` on the facts and acts
  commands reads `dddecl 1`: stores and integrations by name with the types that reach them, an
  uptime each, whether it was validated and whether the client retries on its own; slices by
  namespace; types that observe or retry; and the three numbers of the tolerance arithmetic. A
  declared store is a write outside the process, so a data library the catalogue does not know
  is counted. An uptime that is not validated never raises the expectation above the default
  (`MeasuredRules.MeasureInputsAreDeclared`;
  [#173](https://github.com/Hafeok/decision-driven-analyzers/issues/173)).
- **Unobserved acts and the tolerance gap, and three corrected readings.** The facts command
  writes `acts.unobserved` (acts that write and that neither they nor a decorator of their
  contract record) and `acts.tolerance-gap` (acts whose expected success, from uptime and
  transient error rate on defaults until declared, is below what an act must meet). Generated
  code is no longer proposed or measured; a type called a logger is observability and
  `--observability` names others; a slice is one level under the assembly's root namespace and
  `--slice-depth` sets another (`MeasuredRules.ObservationAndToleranceAreMeasured`,
  `ActMeasuresReadWhatWasWritten`;
  [#171](https://github.com/Hafeok/decision-driven-analyzers/issues/171)).
- **Single responsibility as measures.** `decisiondriven-report facts` writes
  `acts.unreturned-change`, `acts.write-spread`, `acts.mixed-concern`, `acts.unstated-outcome` and
  `acts.slice-scatter`: sites over the acts that write, for the acts in the lists given with
  `--acts` or the proposed ones. A decision sets a tolerance on one and DD0029 to DD0031 report
  against it (`MeasuredRules.SingleResponsibilityIsMeasured`;
  [#169](https://github.com/Hafeok/decision-driven-analyzers/issues/169)).
- **Acts one method at a time, and a command that proposes them.** A list of acts (`ddacts 1`,
  an `AdditionalFile` marked `DdActs`) names acts by documentation id, beside the namespaces
  `[Acts]` names. It declares them only when it cites a decision. `decisiondriven-report acts`
  reads built assemblies and writes a proposed list for each: the methods that reach a write
  outside the process and stand on a boundary, within one contract of the write unless `--within`
  says otherwise; a method further away is written as a comment. A proposal cites no decision, so
  it changes no build (`Acts.ActsAreListed`, `ActsAreProposedFromWhatWasBuilt`;
  [#167](https://github.com/Hafeok/decision-driven-analyzers/issues/167)).
- Three corrections to the act rules, from declaring acts across a whole solution. A method that
  returns `bool` returns its `out` parameters with it, so `TryRead(key, out value)` is no longer
  DD0024; a `ref` parameter and a write through an argument still are. A type nested in another
  has no acts. And for DD0026 a thing is what the act holds, the parameter or the field a write is
  reached through, so a response and its headers are one thing, and so are a counter and a list
  kept in the act's own fields (`Acts.ActReturnsWhatItChanged`, `ActsAreDeclared`,
  `ActWritesOneThing`; [#163](https://github.com/Hafeok/decision-driven-analyzers/issues/163)).
- The act rules no longer run out of memory on a type whose private methods call themselves or
  each other from many places. What a helper throws, writes or carries inline is counted for its
  caller once per kind and not once per path to it
  ([#161](https://github.com/Hafeok/decision-driven-analyzers/issues/161)).
- **`decisiondriven-report facts`** writes the facts file the measured rules read, from built
  assemblies and their portable PDBs: the source checksums are the ones the compiler recorded, so
  nothing is hashed, built or run. `--baseline` takes an earlier facts file and marks each site
  new or base, and `--watch` writes the facts again when an assembly changes. The first measure
  is `seam.unused-members`, the share of interface members nothing calls; an interface with no
  caller among the assemblies read is unknown (`MeasuredRules.FactsComeFromBuiltAssemblies`,
  `UnusedInterfaceMembersAreMeasured`;
  [#159](https://github.com/Hafeok/decision-driven-analyzers/issues/159)).
- **A tolerance on a decision.** A decision in the interim front matter may carry
  `tolerance: <measure> max|min <number> [<scope>]`: a measure id, a bound between 0 and 1, and an
  assembly name or prefix. The generator carries it on the decision's type as
  `public const string Tolerance`, and the measured rules read it from there. Only a tolerance on
  an accepted decision binds, and the tightest of several applies. A line that cannot be read is
  **`DDGEN0007`**, an error. A decision with no tolerance is emitted exactly as before
  (`MeasuredRules.ToleranceIsOnADecision`;
  [#155](https://github.com/Hafeok/decision-driven-analyzers/issues/155)).
- **`DD0028`**, tier 2: a transaction reaches one store. A call to a member named in
  `ArchWritingMembers` that is inside a transaction and goes to anything but the transaction's
  own store is reported at the call, because the transaction cannot revert it. The store is the
  type of what the transaction was started on; an ambient transaction takes the first store
  written inside it; a type and a base or interface of it are one store. The answers are an
  outbox row in the same transaction or a compensating act
  (`Acts.TransactionReachesOneStore`;
  [#153](https://github.com/Hafeok/decision-driven-analyzers/issues/153)).
- **`DD0027`**, tier 2: concerns stay out of domain acts. An act that writes a thing and also
  carries observability or tolerance for success inline is reported once per category, at the
  first site. Observability is a call on a type named in `ArchObservabilityTypes`, added to
  defaults for `ILogger`, `Activity`, `ActivitySource`, `Meter` and its instruments. Tolerance is a
  call on a type named in `ArchToleranceTypes`, or a retry loop around a member named in
  `ArchWritingMembers`. A type that takes an interface it implements in its constructor wraps an
  act: it is where a concern belongs, and it is reported instead when it writes a thing. A read
  that logs, validation, and a catch that returns the failure as the act's outcome are not
  reported (`Acts.ConcernsStayOutOfDomainActs`, `Acts.ValidationIsTheActsRefusal`;
  [#151](https://github.com/Hafeok/decision-driven-analyzers/issues/151)).
- **`DD0026`**, tier 2: an act writes one thing. A thing is the type of the value whose field or
  property is written, or of the first argument to a member named in `ArchWritingMembers`. An act
  that writes two is reported at the first write of the second, with every thing it writes named;
  a type whose acts each write one thing, and not the same one, is reported once on the type.
  Writes inside one transaction count as one thing
  (`Acts.ActWritesOneThing`;
  [#149](https://github.com/Hafeok/decision-driven-analyzers/issues/149)).
- **`ArchWritingMembers`** and **`ArchTransactionStarts`**, two MSBuild lists the act rules read.
  The first names the members that write to a data store or an integration, as
  `Namespace.Type.Member` or `Namespace.Type.*`; a call to one is a write for every act rule, so
  `DD0025` reads it too. The second names where a transaction starts and is added to defaults for
  Entity Framework Core, ADO.NET and `TransactionScope`. Both are unset by default, and unset
  changes nothing (`Acts.WritesAreClassifiedOnce`, `Acts.TransactionReachesOneStore`;
  [#149](https://github.com/Hafeok/decision-driven-analyzers/issues/149)).
- **`DD0025`**, tier 1: an act states its outcome. In a namespace declared with `[Acts]`, an act
  that throws, in its own body or in a private method it calls, or that writes and returns a
  value, returns a type declared with `[ActResult]`: directly, as the `T` of `Task<T>` or
  `ValueTask<T>`, or as a type deriving from or implementing a declared one. A rethrow is not
  reported, and neither is a throw of `ArgumentException` or a type derived from it,
  `UnreachableException`, `NotImplementedException` or `NotSupportedException`. An act that writes
  and returns nothing is `DD0024`'s finding and is not reported twice. Silent until the assembly
  declares an `[ActResult]`, so it reports nothing on upgrade (`Acts.ActStatesItsOutcome`;
  [#147](https://github.com/Hafeok/decision-driven-analyzers/issues/147)).
- **`DD0024`**, tier 1: an act returns what it changed. In a namespace declared with `[Acts]`, an
  ordinary non-private method is reported for an `out` or `ref` parameter, for a write through a
  parameter (an assignment, an increment, a `ref` argument or a call that changes a framework
  collection reached from it), and for a write to its own instance when it returns `void`, `Task`
  or `ValueTask`. A private method's writes are its caller's. A write to a local or to a value the
  method created is not reported, and neither is `Dispose`. Silent in an assembly that declares no
  acts, so it reports nothing on upgrade (`Acts.ActReturnsWhatItChanged`,
  `Acts.WritesAreClassifiedOnce`;
  [#145](https://github.com/Hafeok/decision-driven-analyzers/issues/145)).
- **`[Acts]` and `[ActResult]`**, two generated assembly-level attributes.
  `[assembly: Acts("<namespace prefix>", typeof(<Set>.<Key>))]` declares a namespace whose
  non-private ordinary methods are acts, matched and scoped as `[DomainModel]` is, with
  `IncludeSubNamespaces`. `[assembly: ActResult(typeof(<type>), typeof(<Set>.<Key>))]` declares a
  type whose value says how an act ended; an open generic is named once. **`DD0007`** checks both:
  the decision argument, that an `[Acts]` prefix is a namespace of the assembly, and that an
  `[ActResult]` names a class, struct, record or interface. The report's citation projection lists
  both. No rule reads them yet (`Acts.ActsAreDeclared`, `Acts.ActResultIsDeclared`;
  [#143](https://github.com/Hafeok/decision-driven-analyzers/issues/143)).

## [0.1.0-preview.12] - 2026-10-28

Namespaces as structure. Two new tier-1 rules check that whatever namespace structure a project has
is real: DD0022, a namespace declaration names the file's folder, and DD0023, the namespaces of a
project with `ArchLayer` set form a DAG. No rule requires a minimum number of namespaces or a
minimum depth (`NamesAndNamespaces.NamespaceDepthNotRequired`): a single-namespace assembly
conforms. The report gains a namespace shape section, non-gating. **Breaking, read before
upgrading:**

- **DD0023 may report on upgrade.** A layered project with two namespaces that refer to each other
  compiled under 0.1.0-preview.11 and is an error now. The rule has no switch of its own; the
  adoption path is to upgrade when the namespaces are acyclic, and the fix is to move the type that
  closes the cycle or to merge the two namespaces.
- **DD0005's default list grew** by the six plural kind names `Interfaces`, `Models`, `Dtos`,
  `Enums`, `Exceptions` and `Constants`. A consumer whose `dd_banned_names` is set is unaffected,
  because the setting replaces the list.
- **DD0022 reports every file whose namespace does not name its folder.** The code fix renames the
  declaration; moving the file is the other answer.

### Added

- **`DD0022`**, tier 1: every namespace declaration names the root namespace (`RootNamespace`, or the
  assembly name) followed by the file's folder path relative to the project directory, one segment
  per folder, compared ordinally. A type in the global namespace is reported the same way, and a
  folder whose name is not a C# identifier is itself the finding. Generated code and files outside
  the project directory are not checked; without `ProjectDir` the rule is silent. A code fix
  declares the namespace the folder names (`NamesAndNamespaces.NamespaceMatchesFolder`;
  [#127](https://github.com/Hafeok/decision-driven-analyzers/issues/127)). **Breaking** for a
  consumer whose files do not sit where their namespaces say.
- **`DD0023`**, tier 1: in a project with `ArchLayer` set, type references between the namespaces
  of that compilation form a directed acyclic graph. Every reference on a cycle is reported once, at
  its first location, and the message names the way back. A `using` directive alone is not a
  reference, generated code contributes no edges, and `[DesignDecision]` on a type removes its
  outgoing edges. Like DD0020 it has no switch of its own: a consumer adopts it by upgrading when its
  namespaces are acyclic (`StableDependencyRules.NamespacesAcyclicWithinAssembly`;
  [#129](https://github.com/Hafeok/decision-driven-analyzers/issues/129)). **Breaking** for a
  layered consumer with a cycle between two of its namespaces, which compiled before and is an
  error now.
- **`DecisionDriven.Report`** gains a namespace shape section: per assembly, its namespace count
  and, per namespace, public and total type counts, largest first, with the largest namespace named
  in the Markdown summary. A nested type counts in its outermost type's namespace. Non-gating, like
  everything in the report (`WholeGraphReport.NamespaceShapeInReport`;
  [#132](https://github.com/Hafeok/decision-driven-analyzers/issues/132)).

### Changed

- The generator moved into the `DecisionDriven.Analyzers.Generation` namespace, so its output under
  `obj/` with `EmitCompilerGeneratedFiles` now sits in
  `DecisionDriven.Analyzers/DecisionDriven.Analyzers.Generation.DecisionLedgerGenerator/`. DD0023,
  run over this repository, found the root namespace and `Generation` referring to each other, and
  the generator is the type that closed the cycle
  ([#129](https://github.com/Hafeok/decision-driven-analyzers/issues/129)). Nothing a consumer
  writes names that path.
- **`DD0005`** bans the plural kind names `Interfaces`, `Models`, `Dtos`, `Enums`, `Exceptions`
  and `Constants` by default, as a namespace segment, a root namespace or an assembly name segment.
  A namespace named for the kind of type in it says nothing about what those types are for. Singular
  `Model` and `Services` are not added, and `dd_banned_names` still replaces the list rather than
  extending it (`NamesAndNamespaces.BannedGrabBagNames`, new version;
  [#126](https://github.com/Hafeok/decision-driven-analyzers/issues/126)). **Breaking** for a
  consumer with a public type in a namespace using one of the six names and no `dd_banned_names`
  of its own.

## [0.1.0-preview.11] - 2026-10-27

DD0019 accepts a third `[Memoized]` form, a `HashSet` or `Dictionary` built in a local and published
once, and no longer takes a null test of a `[Memoized]` field for handing it out. Not breaking.

### Added

- **`DD0019`** accepts a third `[Memoized]` form, the **published-once collection**: a private,
  non-readonly `HashSet<T>` or `Dictionary<K, V>` field, or one typed as `IReadOnlySet<T>` or
  `IReadOnlyDictionary<K, V>`, of immutable elements, keys and values, built completely in a local of
  the one writing member (or in one private helper that creates the collection it returns) and
  published once by `Interlocked.CompareExchange(ref field, local, null)` or `field ??= local`. After
  that it is only read. Four new messages report the departures: the local escaping before
  publication, a write after publication, a store that is not the publication of a fresh local, and
  the field handed out; a set or dictionary of mutable elements, keys or values has its own shape
  message. The plain-collection message's design change now names the new form
  (`ImmutableModel.MemoizedFieldsAreVerified`, new version;
  [#119](https://github.com/Hafeok/decision-driven-analyzers/issues/119)). Not breaking: every field
  the form accepts was reported before. A non-readonly `[Memoized]` set or dictionary that was
  reported once for its shape is now verified as this form, so its findings move to the members
  that depart from it.

### Fixed

- **`DD0019`** reported a `[Memoized]` per-key memo as handed out when it was only tested against
  null: `cache is not null ? cache.GetOrAdd(key, static k => Decide(k)) : Decide(key)`. A null test
  (`is null`, `is not null`, `== null`, `!= null`) of a `[Memoized]` field is now a read. The field
  returned, stored or passed is still reported (`ImmutableModel.MemoizedFieldsAreVerified`;
  [#118](https://github.com/Hafeok/decision-driven-analyzers/issues/118)).

## [0.1.0-preview.10] - 2026-10-26

A new marker attribute, **`[Memoized]`**, gives DD0019 a checked idiom for memoised fields. A
cached hash, a cached string or a `ConcurrentDictionary.GetOrAdd` per-key cache on a model class is
verified, not reported, and no `[DesignDecision]` is needed for it. Not breaking: a class without
the attribute is reported exactly as before.

### Added

- **`[Memoized]`**, a new generated marker attribute for a private field of a model class.
  DD0019 verifies such a field as a memo of a pure computation, and stops reporting each write to
  it. Two forms are accepted. The first is a value memo: a field of an immutable type, written only
  by `field ??= expr` or `if (field == sentinel) field = expr`, in one member, from readonly state,
  parameters and calls that change nothing. The second is a per-key memo: a readonly
  `ConcurrentDictionary<K, V>` of immutable values, filled only through `GetOrAdd` with a static
  factory. Each way out of those forms has its own DD0019 message: a plain `Dictionary`, `HashSet`
  or `List` (a race; use a `ConcurrentDictionary`), a mutable type, a second writing member, a
  factory that is not static, and any other write. `[Memoized]` takes no decision argument
  (`ImmutableModel.MemoizedFieldsAreVerified`, new; `DecisionsAsTypes.AttributesAreSourceGenerated`
  and `AttributesTakeOneDecisionType`, amended;
  [#114](https://github.com/Hafeok/decision-driven-analyzers/issues/114)). Not breaking: without
  the attribute, DD0019 reports exactly what it reported before.

## [0.1.0-preview.9] - 2026-10-23

DD0019 no longer reports a model class for reading a collection it holds: `Contains`, `TryGetValue`,
`ContainsKey` and the other reads below pass, and writes still report. **Breaking, narrowly, for a
consumer that builds with warnings as errors:** DD0019 now also sees a writing method of a held
collection passed as a delegate.

### Changed

- **`DD0019`** reports a method group of a held mutable collection passed as a delegate,
  `more.Where(items.Add)`, the same as the call it stands for. Before, only a direct call was seen
  (`ImmutableModel.DomainModelImmutable`, amended;
  [#107](https://github.com/Hafeok/decision-driven-analyzers/issues/107)). **Breaking** for a model
  class that hands a writing method of a field out as a delegate.

### Fixed

- **`DD0019`** reported a call that only reads a collection the class holds as a mutation:
  `named.Contains(g)` on a `HashSet<int>`, `ids.TryGetValue(k, out id)` on a `Dictionary<string, int>`.
  A call is now a read when the method implements a member of `IReadOnlyCollection<T>`,
  `IReadOnlyList<T>`, `IReadOnlyDictionary<K,V>` or `IReadOnlySet<T>` that the field's type
  implements, matched through the interface map, or is `Contains` on a `HashSet<T>`/`ISet<T>`,
  `ContainsKey`, `ContainsValue`, `IndexOf`, `GetEnumerator` or `TryGetValue` on a `System.Collections`
  type. `Add`, `Remove`, `Clear`, `TryAdd`, an indexer set and every call the rule cannot classify
  still report (`ImmutableModel.DomainModelImmutable`, amended;
  [#107](https://github.com/Hafeok/decision-driven-analyzers/issues/107)).

## [0.1.0-preview.8] - 2026-10-08

**Breaking for a consumer that builds with warnings as errors.** DD0020 is new and tier 1, and
DD0019 now reports a model class whose methods change it. The N-Triples reader now reads the ledger
export's ruled shape: set ids from the `ledger:set` IRI, every `rdf:type` of a node, and revocations
as their own nodes, with the old on-node shape still read and warned about (`DDGEN0006`).

### Added

- **`DDGEN0006`** (new, warning). An acceptance revoked with `ledger:revokedAt` on the acceptance
  node, the shape the ledger export no longer writes. It is still read as revoked; the warning says
  to re-export (`DecisionsAsTypes.RevocationIsItsOwnNode`;
  [#83](https://github.com/Hafeok/decision-driven-analyzers/issues/83)).
- **`[DomainModel]`** gains `IncludeSubNamespaces`, default `true`. A prefix still takes in every
  namespace under it; `IncludeSubNamespaces = false` makes only the named namespace model, so an
  assembly whose model is its root namespace can keep a public sibling below it outside the model.
  DD0010, DD0013 to DD0016, DD0019 and the report's cohesion metric all read it
  (`DecisionsAsTypes.DomainModelIncludesSubNamespaces`, new;
  [#46](https://github.com/Hafeok/decision-driven-analyzers/issues/46)).
- **`DD0001`** gains an opt-in finding. With `dd_require_layer = true` in a `.globalconfig`, a project
  in family `F` whose assembly name begins `F.` and which sets no `ArchLayer` is reported itself;
  `*.Tests` assemblies stay exempt. Off by default, so adoption stays quiet until the consumer says
  every project is placed (`StableDependencyRules.FamilyProjectDeclaresLayer`, new;
  [#48](https://github.com/Hafeok/decision-driven-analyzers/issues/48)).
- **`DD0020`** (new, tier 1). `dynamic` is an error in any project with `ArchLayer` set, as a
  declared type or as a dynamically bound operation; a dynamically bound call reaches whatever the
  runtime object happens to be, which is the loophole DD0001 and DD0011 close for static types
  (`StableDependencyRules.NoDynamicInLayeredProjects`, new). `CallbackLoopholeNeedsNoRule` is
  amended: banned symbols cannot close it, because they never see the binder calls the compiler
  writes ([#69](https://github.com/Hafeok/decision-driven-analyzers/issues/69)). **Breaking** for a
  layered project that uses `dynamic`.

### Changed

- **`DD0019`** now reads method bodies. A non-private instance method on a model class that writes
  one of the class's own instance fields or properties, or invokes a member of a field whose type
  DD0004 judges mutable, is reported, directly or through one private helper in the same type.
  Before, a class whose members were all private and readonly passed however its methods changed
  it (`ImmutableModel.DomainModelImmutable`, amended to name method bodies and to put mutation
  deeper than one helper out of scope;
  [#47](https://github.com/Hafeok/decision-driven-analyzers/issues/47)). **Breaking** for a model
  class whose public methods change it: the build reports DD0019 on each.

### Fixed

- **README** did not say what `DdLedgerDirectory` does. A new section, "Where the decisions come
  from", gives the per-project default, the two non-recursive globs onto `DdLedger` metadata, why a
  `README.md` beside the set files is harmless, and the hand-written `AdditionalFiles` form. The
  `.targets` comment no longer says an empty value turns the globbing off; empty is the default
  ([#44](https://github.com/Hafeok/decision-driven-analyzers/issues/44)).
- **README** quick start referenced the package with `PrivateAssets="all"` only, while ADR-A02
  prescribes `IncludeAssets="analyzers;build"` as well. The quick start and the samples now use
  both, and `TwoPackages.DevelopmentTimeOnly` (amended) states the same reference form
  ([#45](https://github.com/Hafeok/decision-driven-analyzers/issues/45)).
- **`DD0005`** decision and rule page disagreed about `dd_banned_names`. The decision said the list
  was "configurable"; the rule page said the option replaces it. `NamesAndNamespaces.BannedGrabBagNames`
  (amended) and ADR-A06 now say it replaces the list rather than extending it, so setting it to add
  one name drops the ten defaults. The rule page also said an empty value turns the rule off, which
  it never did: an empty value leaves the default list in force, and a test now says so
  ([#49](https://github.com/Hafeok/decision-driven-analyzers/issues/49)).
- **`DD0004`** reported a static property with no backing field, such as `=> Names.Where(...)`, as
  though it held a value of its return type, and named a computed sequence a static registry. Only a
  property with storage, an auto-property or one whose accessor uses `field`, is now checked by its
  type; a computed one holds nothing and is not reported. A settable static property is reported as
  before ([#80](https://github.com/Hafeok/decision-driven-analyzers/issues/80)).
- **`DD0016`** reported the constructor of a type wrapping one `bool`, the shape DD0014 asks for, as
  taking a flag. The one-parameter constructor or static factory of a single-`bool` wrapper, taking
  that `bool`, is now exempt, as DD0013 exempts a wrapper's own primitive
  (`PrimitiveFreeSurfaces.FlagArgumentsWarning`, amended). The message also described every call
  site as `Member(x, true)`, including one-parameter members; it now reads the call from the
  member's parameters, `new T(...)` for a constructor
  ([#60](https://github.com/Hafeok/decision-driven-analyzers/issues/60)).
- **`[HotPath]`** could not be applied to an interface (CS0592), so a `[Contract]` interface, the
  contract most likely to be on a hot path, could not be marked as a whole. `HotPathAttribute` now
  has `AttributeTargets.Interface`, and DD0013 exempts the members of a marked interface as it does
  a marked class or struct
  ([#61](https://github.com/Hafeok/decision-driven-analyzers/issues/61)).
- **N-Triples reader** took the object of `ledger:set` as the set id verbatim. The export writes it as
  an IRI, `<urn:ledger-set:sample-set>`, so the generated set class and its `SetId` were named after
  the whole IRI. The set id is now the IRI's local part; a literal is read unchanged. A fixture
  export in the ledger's shape is tested alongside the older hand-written form
  ([#81](https://github.com/Hafeok/decision-driven-analyzers/issues/81)).
- **N-Triples reader** kept one `rdf:type` per node, the last one read. The export types every node
  twice, `ledger:` and `prov:`, and it was read correctly only because code-point order happens to
  put the `prov:` line first; any other order dropped every decision, version and acceptance
  silently. Every type is now kept, and a node is selected by the `ledger:` type among them
  ([#82](https://github.com/Hafeok/decision-driven-analyzers/issues/82)).
- **N-Triples reader** decided "revoked" only from `ledger:revokedAt` on the acceptance node, so
  against an export that writes a revocation as its own `ledger:Revocation` node, a revoked
  acceptance read as live. A revocation node now revokes the acceptance it names with
  `ledger:revokes`, taking when, who and why from its `prov:generatedAtTime`,
  `prov:wasAttributedTo` and `ledger:revocationReason`. The on-node shape is still read, and either
  shape is enough
  ([#83](https://github.com/Hafeok/decision-driven-analyzers/issues/83)).

## [0.1.0-preview.7] - 2026-10-08

### Fixed

- **`DD0010`** read `ArchContractTypeAssemblies` only up to the first `;`, so with
  `<ArchContractTypeAssemblies>A;B</ArchContractTypeAssemblies>` it reported every type from `B`.
  The compiler reads a visible MSBuild property from a generated analyzer config file, and that
  file's parser takes everything after a `;` as a comment. The package now hands the analyzers the
  list with `,` as its separator; `A;B` is written as before, and every assembly in it is accepted
  (#85).

## [0.1.0-preview.6] - 2026-09-29

### Fixed

- **`DD0004`** reported a `static readonly` field of a type derived from an exempt base, such as
  `UTF8Encoding` or a source-generated `Regex`, because the exemption matched the base's name only.
  A class derived from `Regex`, `Encoding`, `ArrayPool<T>` or `MemoryPool<T>` is now exempt with it
  (#53).
- **`DD0016`** reported the `disposing` parameter of the framework's dispose pattern,
  `protected virtual void Dispose(bool disposing)`, which CA1063 requires on an unsealed disposable
  type. The pattern, or an override of it, on an `IDisposable` type is no longer reported
  (`PrimitiveFreeSurfaces.FlagArgumentsWarning`, amended; #74).
- **`DD0010`** checked the `internal` and `private protected` members of a `[Contract]` class, which
  no consumer outside the assembly can reach. An internal constructor that builds the contract from
  engine state was reported for naming the engine type. It now checks only members reachable from
  outside the assembly: `public`, `protected` and `protected internal` (#71).
- **`DD0017`** reported a switch over a hierarchy declared in a referenced assembly as open when a
  `private protected` or `internal` constructor closed it. A reference assembly carries neither, so
  the base showed no constructor and read as open, and leaves were looked for in the consuming
  compilation instead of the defining one. A referenced base is now closed when no constructor is
  callable from outside its assembly and every type its assembly derives from it, enumerated from
  metadata, is sealed (#73).
- **`[HotPath]` can mark a constructor.** The generated attribute's usage left `Constructor` out,
  so a struct's constructor could be marked hot only by marking the whole type, which held every
  other member of the type to the same rules (#72).

## [0.1.0-preview.5] - 2026-09-27

### Fixed

- **`DD0013`** reported members whose signature the type does not choose: `Equals(object)`,
  `GetHashCode()` and `ToString()` overrides, and implementations of framework interfaces such as
  `IComparable<T>.CompareTo`. A hand-written wrapper following DD0014's value-equality advice was
  reported for doing so. Overrides of members declared in another assembly, and implementations of
  interfaces declared in another assembly, are now boundary members
  (`PrimitiveFreeSurfaces.BoundaryMembersExempt`, amended); the consumer's own interfaces and base
  classes stay checked ([#59](https://github.com/Hafeok/decision-driven-analyzers/issues/59)).
- **`DD0013`, `DD0014`, `DD0015`, `DD0016` and `DD0019`** read a model type's visibility from its
  declaration alone, so `public` members of a `private` nested record, or of an `internal` class, in
  a `[DomainModel]` namespace were reported as model surface, and DD0019 checked a `public` type
  nested inside an internal one. A model type is now one that is externally visible: it and every
  type containing it public (`PrimitiveFreeSurfaces.NoNakedPrimitivesOnModelAndContract` and
  `ImmutableModel.DomainModelImmutable`, amended)
  ([#62](https://github.com/Hafeok/decision-driven-analyzers/issues/62)).
- **`DD0016`** honoured `[DesignDecision]` only on the member owning the `bool`, so a positional
  record's `bool` had no exception path: its primary constructor cannot carry an attribute. The
  citation now answers from the member or from its type, as it does for DD0013
  (`PrimitiveFreeSurfaces.FlagArgumentsWarning`, amended)
  ([#64](https://github.com/Hafeok/decision-driven-analyzers/issues/64)).
- **`DD0010`** offered "mark it itself `[Contract]`" for a struct or an enum of the current assembly,
  which `ContractAttribute` cannot be applied to (CS0592). For a struct or an enum both paths now
  point at the model: move it into a namespace already declared, or declare the one it is in
  (`Contracts.ContractVocabularyAllowList`, amended)
  ([#63](https://github.com/Hafeok/decision-driven-analyzers/issues/63)).

## [0.1.0-preview.4] - 2026-09-26

**Breaking for a ledger with a key equal to its set's generated class name, or to `SetId`.** The
build fails with `DDGEN0005` instead of `CS0542`; see below.

### Fixed

- **`DDGEN0005`** (new). A decision key equal to its set's generated class name, or to `SetId`,
  compiled to a nested class the compiler rejects (CS0542, CS0102) inside generated code, failing
  every consuming project at a line of a file nobody wrote. The generator now reports it against the
  ledger and leaves that one decision out, so the rest of the namespace still compiles
  ([#52](https://github.com/Hafeok/decision-driven-analyzers/issues/52)). **Breaking** for a ledger
  that has such a key: the build fails with `DDGEN0005` instead of `CS0542`.
- **Generated types collided across `InternalsVisibleTo`** (CS0436). Every compilation gets its own
  `internal` copy of the attributes, `ExceptionScope` and the decision types, so a test assembly that
  sees its library's internals saw two of each, and the compiler warned on every use, an error under
  warnings as errors. Every generated type is now `[Microsoft.CodeAnalysis.Embedded]`, which the
  compiler never imports into another compilation. Rules still match the attributes by full name
  ([#51](https://github.com/Hafeok/decision-driven-analyzers/issues/51)).
- **`DD0008`** reported a package's content files. A test framework compiles helper sources from its
  package into every test project, headed `<auto-generated>`, and DD0008 asked the consumer to
  delete a header in a file in the package cache. Code under the NuGet package root is now counted
  with generated code (`RuleTiers.GeneratedCodeIsExempt`, amended), read from `NuGetPackageRoot`,
  which the package makes visible to the analyzers
  ([#50](https://github.com/Hafeok/decision-driven-analyzers/issues/50)).
- **`DD0017`** could never count an abstract record hierarchy as closed. The compiler gives every
  non-sealed record a `protected` copy constructor and forbids declaring it narrower, so an abstract
  record base with a `private protected` constructor and sealed leaves was reported on every switch.
  The copy constructor is now set aside when deciding closedness
  (`Hierarchies.ClosedHierarchiesAreSealed`, amended; the narrow door it leaves is stated on the
  rule page) ([#54](https://github.com/Hafeok/decision-driven-analyzers/issues/54)).

## [0.1.0-preview.3] - 2026-09-25

**Breaking for a consumer with a hand-written file that claims to be generated.** DD0008 now reports
it; see below.

### Changed

- **`DD0008` reports every request to look away** (`RuleTiers.GeneratedCodeIsExempt`, amended).
  Code is generated only if a source generator produced it in this compilation, its file is named
  `*.g.cs`, `*.generated.cs` or `*.designer.cs`, or it lies in the project's intermediate output
  directory. Anywhere else, an `<auto-generated>` header, `[GeneratedCode]` on any symbol,
  `generated_code = true` in `.editorconfig`, or a name only Roslyn counts as generated
  (`*.g.i.cs`, `TemporaryGeneratedFile_*`) hid the file or symbol from every other rule with no
  citation; each is now a DD0008 error. The package makes `IntermediateOutputPath` visible to the
  analyzers to recognise build-task output such as the SDK's `AssemblyInfo.cs`.

- **The generated-code exemption is a decision.** Every rule but DD0008 has always skipped
  generated code; `RuleTiers.GeneratedCodeIsExempt` now says so, with DD0008 as the stated
  exception, and a test holds every analyzer in the package to it.

- **A published package is the tested package.** Publishing used to rebuild and repack from the
  tag, and a tag push published without waiting for CI; `0.1.0-preview.2` was pushed while CI on
  its commit was still running, as bytes the samples job never saw. The publish run now runs the
  full check set first and pushes the packages that run built and tested, and only once every check
  has passed and the `nuget` environment's approval is given (`release-process`).

### Fixed

- **`DD0008`** reported nothing in generated code. It asked Roslyn to analyse generated files but
  not to report in them, so a `#pragma warning disable` for a DD rule in a `*.g.cs` file or one
  starting with `// <auto-generated/>` went unseen - in the one place every other rule does not
  look. It now reports there.

## [0.1.0-preview.2] - 2026-09-25

The third prerelease: the evidence that the package works as a package, the three defects that
evidence found in `0.1.0-preview.1`, and the whole-graph report. No rule is added and no severity
is raised.

### Added

- **The samples job tests the package.** `samples/Consumer` builds against the `DecisionDriven.Analyzers`
  nupkg the build job produced, and a violating sample per rule must report each of DD0001-DD0019
  and DDGEN0001 exactly once, with the conforming build silent. It found three defects the in-memory
  tests could not, all in rules new in `0.1.0-preview.1` and all shipped in it; they are under
  *Fixed* below.
- **`DecisionDriven.Report`**, the whole-graph report, as a .NET tool. Reads built assemblies as
  metadata, never loading them, plus the repository's git history and ledger. Per layered assembly:
  Ca, Ce, instability, abstractness and distance from the main sequence, marking an assembly less
  stable than one above it. Per `[Contract]` interface: members, implementers, and what each caller
  uses. Per `[DomainModel]` type: LCOM4. And the citation projection: one `ledger:Citation` per
  citing symbol as N-Triples, dated by the commit that introduced it and tied to the decision's tip
  as the ledger stood then, with a Markdown summary of uncited decisions, citations of a version
  that is no longer the tip, and decisions newly cited since a ref. Report-only; nothing gates.

### Changed

- **`DecisionDriven.Report` produces a report.** With no arguments it still prints its version, as
  earlier versions did; given `--assembly` it now writes `report.md` and `citations.nt`.

### Fixed

- **`DD0007`** rejected every citation of a real decision in every consumer. A real build roots
  generator output in the compiler's output directory; the provenance check matched from the
  start of the path, which only an in-memory driver produces. It now anchors on the directory this
  compilation's generator run used, which is also a tighter check than the path shape.
- **`DD0008`** reported a `#pragma` inside an inactive `#if` branch, which suppresses nothing.
- **`DD0017`** warned on an `internal` base with every leaf sealed, which nobody outside the
  assembly can derive from.

## [0.1.0-preview.1] - 2026-09-25

The second prerelease: the remaining thirteen rules.

**Breaking for a consumer that builds with warnings as errors.** Thirteen rules are new. DD0007 to
DD0015, DD0018 and DD0019 are errors; DD0016 and DD0017 are tier-2 warnings, which warnings as
errors makes errors too. Adopting this version in a project with `ArchLayer` declared will report
every public interface without `[Contract]` (DD0009), and every contract signature naming a type of
its own assembly outside a `[DomainModel]` namespace (DD0010): declare `[DomainModel]` before adding
`[Contract]`, which the README's quick start now says first. DD0018 runs in every non-test project
whether or not it declares a layer.

**Known defects.** This version was tagged before the samples job existed, and carries the three
defects that job then found, fixed in the next prerelease. The first one makes it unusable for a
consumer that cites any decision: **DD0007** reports every citation of a real decision in a real
build, and it is an error that DD0008 does not allow to be suppressed. **DD0008** also reports a
`#pragma` inside an inactive `#if` branch, and **DD0017** warns on an `internal` base whose leaves
are all sealed. Skip this version.

### Added

- **`DD0007`** - a cited decision is a type the generator emitted from the ledger, not a
  hand-written one of the same shape, and `Role` and `Scope` are present where they are required.
- **`DD0008`** - no `#pragma warning disable`, `[SuppressMessage]` or `.editorconfig` severity
  below a rule's declared tier, for any id in the `DD`, `DDBUILD` or `DDGEN` families. The rule is
  not configurable, so it cannot be silenced by the mechanisms it reports. A product package's own
  prefix is added with `dd_rule_id_prefixes` in `.editorconfig`.
- **`DD0009`** - every public interface, abstract class and delegate in a layered project carries
  `[Contract]` citing a decision. No member-count threshold.
- **`DD0010`** - types on a contract signature come from the BCL, a `[DomainModel]` namespace of the
  current assembly, an assembly named in `ArchContractTypeAssemblies`, or are themselves
  `[Contract]`-marked. Generic arguments and array elements are checked like anything else.
- **`DD0011`** - a contract parameter is data: an interface or abstract-class parameter that no
  decision declares a contract is an error, as is `object`. Delegates, enums, spans,
  `CancellationToken`, type parameters and the framework's own interfaces are data.
- **`DD0012`** - `NotSupportedException` thrown anywhere inside a member that implements or
  overrides one. Contract rules are scoped to projects with `ArchLayer` declared, excluding
  composition roots and `*.Tests` assemblies.
- **`DD0013`** - no naked primitives on `[Contract]` members or externally visible members of
  `[DomainModel]` types. Arrays, tasks and sequences are looked through; spans and memories are not,
  whatever they hold. `bool`, enums and type parameters are never banned. The parse and format
  boundary, the wrapper's own constructors and factories, and `[HotPath]` members are exempt, as is
  a wrapper's own primitive on its own members. The list is extended, never shortened, with `dd_banned_primitive_types_add`: a list a
  consumer could shorten would be a suppression path around the rule with no citation anywhere.
- **`DD0014`** - a `[DomainModel]` type wrapping one primitive is a `readonly record struct`, or a
  `readonly struct` with value equality. A class, a mutable struct and a struct relying on the
  default `ValueType.Equals` each get their own sentence.
- **`DD0015`** - no `implicit operator` to or from a banned primitive on a `[DomainModel]` type.
  Explicit operators and named accessors are how the conversion stays visible at the call site.
- **`DD0016`** (tier 2, **warning**) - a `bool` parameter on a contract or public model member.
  `out`/`ref` bools, delegates returning `bool` and `bool` returns are not flags. The first tier-2
  rule, with its false-positive story written before the analyzer.
- **`DD0017`** (tier 2, **warning**) - a `switch` testing two or more subtypes of a base nothing
  closed. Closed means a `private` or `file` constructor, or an `internal` one with every derived
  type in the compilation sealed. Framework hierarchies are excluded by default. A throwing discard
  arm still warns: it moves the failure from the build to a user, which is the defect rather than a
  defence against it.
- **`DD0018`** - `NotImplementedException` anywhere in a non-test assembly, whether or not the
  project has declared a layer: unlike the contract rules it is about the code, not the surface. Its second path is not
  `[DesignDecision]`: a deliberate stub is a `[DesignDecision]`-marked `NotSupportedException`,
  which DD0012 tracks and the report tool lists.
- **`DD0019`** - public types in `[DomainModel]` namespaces are immutable: `init` setters only, no
  non-`readonly` fields, no mutable collection members (arrays included), readonly structs. A sealed
  `*Builder` in the same namespace is the escape hatch, and DD0010 now keeps builders off contract
  signatures, which `BuildersAreTheEscapeHatch` requires and ADR-A11 wrongly assumed was already so.

### Changed

- **The generator marks what it emits.** Every set and decision type now carries
  `[System.CodeDom.Compiler.GeneratedCode("DecisionDriven.Analyzers", "<version>")]`, which is half
  of how DD0007 tells a generated decision from a hand-written one.
- **The rule pages say how to apply their fixes**, or that a rule has none and why, for every rule.

## [0.1.0-alpha.0.21] - 2026-09-24

The first prerelease. Nothing had been published before it.

### Added

- **The decision ledger source generator.** Reads the decisions a repository has filed and emits
  one static class per set with one nested type per decision, so a citation is a type reference the
  compiler checks. Emits the marker attributes `Contract`, `DomainModel`, `HotPath`,
  `DesignDecision` and `ArchLayer`, and the closed `ExceptionScope` enum, into each consuming
  compilation. A decision with no unrevoked acceptance of its tip version is obsolete as a warning;
  a revoked decision with no successor is obsolete as an error; supersession is neither.
- **The interim decision format.** A markdown set file with YAML front matter carrying `set`,
  `namespace`, and decisions with `key`, `statement`, `accepted-by`, `accepted-at` and `revoked-at`.
  This is the form used until `decision-cli` can export the ledger, and it is deleted once it can.
  The N-Triples reader for that export is implemented and has no producer yet.
- **`DD0001`** - a reference within a family points strictly downward, read from the referenced
  assembly's metadata so package references are checked like project references.
- **`DD0002`** - every `InternalsVisibleTo` target is a test assembly.
- **`DD0003`** - services are resolved only in the composition root.
- **`DD0004`** - no mutable static state, including the static registry.
- **`DD0005`** - no grab-bag name on an assembly or a namespace.
- **`DD0006`** - public types live under the assembly's root namespace.
- **The code-fixes assembly.** `DecisionDriven.Analyzers.CodeFixes`, packed alongside the analyzers
  in `analyzers/dotnet/cs`: the documented-exception placeholder, which does not compile by design,
  for `DD0002` and `DD0003`, and the design-change fix for `DD0002`. (This entry first said the
  placeholder covered every DD rule. It never did: it is registered for DD0001 to DD0003, and DD0001
  reports on the compilation, where there is no declaration to put it on.) Apply them from a terminal with
  `dotnet format analyzers --diagnostics <id>`.
- **`DDBUILD0001`** - the Roslyn pin matches the floor the analyzers declare, so a dependency bump
  cannot quietly drop support for the oldest SDK in the band.
- **`DDBUILD0002`** - no package is produced without its code-fixes assembly.
- **`DDGEN0001`-`DDGEN0004`** - the decision input is well formed: no duplicate key in a namespace,
  no key that is not an identifier, no key changed between versions, no unparseable export line.
- `DecisionDriven.Report`, a .NET tool, reporting its version.

### Notes for consumers

Every decision in this repository's own `docs/decisions/` is unaccepted, which is the mechanism
working rather than an oversight: citing one produces `CS0618` on every citation, so they are usable
on a branch and will not ship under `TreatWarningsAsErrors`.

[Unreleased]: https://github.com/Hafeok/decision-driven-analyzers/compare/v0.1.0-preview.12...main
[0.1.0-preview.12]: https://github.com/Hafeok/decision-driven-analyzers/tree/v0.1.0-preview.12
[0.1.0-preview.11]: https://github.com/Hafeok/decision-driven-analyzers/tree/v0.1.0-preview.11
[0.1.0-preview.10]: https://github.com/Hafeok/decision-driven-analyzers/tree/v0.1.0-preview.10
[0.1.0-preview.9]: https://github.com/Hafeok/decision-driven-analyzers/tree/v0.1.0-preview.9
[0.1.0-preview.8]: https://github.com/Hafeok/decision-driven-analyzers/tree/v0.1.0-preview.8
[0.1.0-preview.7]: https://github.com/Hafeok/decision-driven-analyzers/tree/v0.1.0-preview.7
[0.1.0-preview.6]: https://github.com/Hafeok/decision-driven-analyzers/tree/v0.1.0-preview.6
[0.1.0-preview.5]: https://github.com/Hafeok/decision-driven-analyzers/tree/v0.1.0-preview.5
[0.1.0-preview.4]: https://github.com/Hafeok/decision-driven-analyzers/tree/v0.1.0-preview.4
[0.1.0-preview.3]: https://github.com/Hafeok/decision-driven-analyzers/tree/v0.1.0-preview.3
[0.1.0-preview.2]: https://github.com/Hafeok/decision-driven-analyzers/tree/v0.1.0-preview.2
[0.1.0-preview.1]: https://github.com/Hafeok/decision-driven-analyzers/tree/v0.1.0-preview.1
[0.1.0-alpha.0.21]: https://github.com/Hafeok/decision-driven-analyzers/tree/acb256b8378b848fac5d16bf1d285959b81e2e38
