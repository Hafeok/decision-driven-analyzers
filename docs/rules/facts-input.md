# Facts input: what the measured rules read

`MeasuredRules.FactsArriveAsAnAdditionalFile`. A measure over a whole solution cannot be computed
inside one compilation. A host computes it and writes a **facts file**; the analyzers read that
file and report what it says at the symbols it names (DD0029 to DD0031). The analyzers compute
none of it, do no I/O of their own and start no process.

This page is the reader contract, as `ledger-input.md` is for the ledger. The reader and the
writer are one file, `src/DecisionDriven.Analyzers/Facts/FactsFile.cs`, compiled into both the
analyzers and the command that writes facts, `decisiondriven-report facts`.

## How a facts file reaches the analyzers

As an `AdditionalFile` with `DdFacts` metadata. The package passes one by itself:

| Setting | Default | Effect |
| --- | --- | --- |
| `DdFactsFile` | `decision-driven.ddfacts` in the project's intermediate directory (`obj/`) | The facts file for this project. A file that is not there adds nothing. |

A consumer may pass more with `<AdditionalFiles Include="..." DdFacts="facts" />`. Several files
are read as one. A file may hold the facts of many assemblies; a compilation reads the records that
name its own assembly.

## Writing a facts file

`MeasuredRules.FactsComeFromBuiltAssemblies`. The report tool writes one, from built assemblies and
their portable PDBs. It builds nothing, restores nothing and runs nothing.

```
decisiondriven-report facts --assembly <file-or-directory>... [--repo <dir>] [--out <file>]
                            [--baseline <facts-file>] [--watch]
                            [--acts <file-or-directory>] [--within <contracts>]
                            [--declarations <file>] [--errorlog <file-or-directory>]
```

| Option | Default | Effect |
| --- | --- | --- |
| `--assembly` | none, and at least one is needed | A built assembly, or a directory whose `*.dll` are read. |
| `--repo` | the current directory | The repository root. A deterministic build writes `/_/` in place of it in the PDB, and the root is put back so that the paths are the ones the compiler is given. |
| `--out` | `artifacts/decision-driven.ddfacts` | The facts file, one for all the assemblies read. It is left alone when nothing in it changed. |
| `--baseline` | none | An earlier facts file. A site in it is `base`, any other is `new`. With none, every site is `new` and the file has no `baseline` record. |
| `--watch` | off | Keep running, and write the facts again whenever an assembly changes. |
| `--acts` | none | A list of acts, or a directory of `*.ddacts`; repeat for more. The `acts.*` measures are over these. A list is measured whether or not it cites a decision. With none, they are over the proposed acts (see [acts input](acts-input.md)). |
| `--declarations` | none | What the solution declares for the `acts.*` measures: stores and integrations with their uptime, slices, types that observe or retry, and the three numbers (see [declarations input](declarations-input.md)). An option below replaces what the file says. |
| `--errorlog` | none | A compiler error log (SARIF), or a directory searched for `*.sarif`; repeat for more. Where a log holds DD0032's count for a measure and an assembly, that count and its sites are written in place of what was read from the assembly. |
| `--slice-depth` | 1 | How many namespace levels under an assembly's root namespace make a slice. 0 makes the assembly one slice. |
| `--observability` | none | A type or namespace prefix that is observability, beside the defaults; repeat for more. |
| `--uptime` | 0.9995 | The expected uptime of every store and integration. |
| `--required-success` | 0.999 | What an act must succeed at. |
| `--transient-error` | 0.01 | The share of calls that fail and would succeed if tried again. |
| `--within` | 1 | With no `--acts`: how many contracts may stand between a proposed act and its write. It is also how far an act may be from a write outside the process and still count as writing. |

Point every project at the one file, in `Directory.Build.props`:

```xml
<PropertyGroup>
  <DdFactsFile>$(MSBuildThisFileDirectory)artifacts/decision-driven.ddfacts</DdFactsFile>
</PropertyGroup>
```

The exit code says whether the facts were written, never what they are: 0 written, 1 inputs that
could not be read, 2 a command line that could not be understood.

Facts are one build behind by construction: they describe the assemblies that were read, and the
`source` records are how a compilation knows which of them still hold. The order that keeps them
current is build, then `facts`, then the build whose diagnostics are read. Under `--watch` the
second step happens by itself.

### Measures written

| Measure | Opportunity | Site | Unknown |
| --- | --- | --- | --- |
| `seam.unused-members` | A member of an interface written in an assembly that was read. A property, an event, or a method name: an overload set is one member. | A member no method body in the assemblies read calls. An implementation is not a call. | The members of an interface with no call to any of its members among the assemblies read: its callers were not read. |

| `seam.excess` | A unit of what an interface costs as it stands: its seam, and what is left to each calling type. | A unit of that cost above the best nearby structure found. | The seam of an interface nothing that was read calls. |
| `seam.uncut-interfaces` | An interface that something read calls. | One with at most one implementation or at most one calling type. | An interface nothing that was read calls. |
| `acts.unreturned-change` | An act that writes, or takes a by-reference parameter. | One that changes its own state and returns `void`, `Task` or `ValueTask`; takes a `ref`, or an `out` without returning `bool`; or changes what a parameter holds. | None. |
| `acts.write-spread` | An act that writes. | One that writes more than one thing. | None. |
| `acts.mixed-concern` | An act that writes. | One that also calls an observability type or Polly. | None. |
| `acts.unstated-outcome` | An act that writes or throws. | One that throws and does not return a declared `ActResult`. | None. |
| `acts.slice-scatter` | A thing some act writes, counted in the assembly that defines it. | Each slice beyond the first whose acts write it. | None. |
| `acts.unobserved` | An act that writes. | One that neither it, a decorator of its contract nor what the host wires records. | None. |
| `acts.tolerance-gap` | An act that needs at least one dependency. | One whose expected success is below the required success. | None. |
| `acts.unretried-dependency` | An act that needs at least one dependency. | One with a dependency nothing retries. | None. |
| `acts.inline-dependencies` | An act that needs at least one dependency. | One whose expected success is below the required success with every dependency retried. | None. |

`MeasuredRules.UnusedInterfaceMembersAreMeasured`, `SeamExcessIsMeasured`,
`UncutInterfacesAreMeasured`. A tolerance looks like
`tolerance: seam.excess max 0.2 MyCompany.`.

#### How `seam.excess` counts

Units: one for the interface's declaration, one for each implementation, one for each property and
event, and for each method one plus one per parameter. An overload set is one member whose units
are the sum of its overloads.

A caller is a type that calls the interface. Left to it are:

- every unit of the members it does not use;
- every cast (`is`, `as`, a cast expression) down to a type that implements the interface, in a
  method that also uses the interface;
- every call that passes a literal `true` or `false` to a member whose last parameter is a `bool`.

The total is the seam plus what is left at every caller. The best found is the lowest total among:
the interface as it is; the interface without the members nobody calls; and the callers grouped by
the members they use, with groups merged one pair at a time down to one. A group costs its own
declaration, one per implementation and its members, and a caller takes the smallest group that
holds what it uses. With more than 48 distinct groups only the first two are tried.

The finding is at the interface:

```text
'Fix.Store.IStore' costs 21: a seam of 9 and 12 left to its 3 callers. Best found is 14: split it into 2 roles, {Count, Read} and {Flush, Write}
```

It is a search over nearby structures and not a proof. It does not read null checks on what a
member returned, does not weight a caller by how often it changes, and sees only the callers in the
assemblies it was given.

### How the `acts.*` measures read

`MeasuredRules.SingleResponsibilityIsMeasured`. They are single responsibility as shares: DD0024
to DD0027 report at an act, and these count how many of an assembly's acts they would.

| Term | How it is read from a built assembly |
| --- | --- |
| An act | A method in a list given with `--acts`, or a proposed one. |
| It writes | It stores to an instance field, or calls a property setter, of its own instance or of a type it takes as a parameter or keeps in a field; or it reaches a write outside the process within `--within` contracts. A private method's writes are its caller's, and so are a lambda's and an async method's. |
| A thing | The act's own instance, or a type written in the assemblies read. |
| A slice | The assembly's root namespace, which is the longest namespace all its written types share, and `--slice-depth` levels under it. `Shop.Orders.Commands` and `Shop.Orders.Queries` are one slice. |
| Observability | `Microsoft.Extensions.Logging`, `Activity`, `ActivitySource`, `System.Diagnostics.Metrics`, Serilog, NLog, log4net, OpenTelemetry, any type whose name ends in `Logger`, and what `--observability` names. |
| A decorator | A type that implements a contract the act's type implements and keeps one in a field. What it carries, the act has around it. |
| A dependency | A contract the act calls whose member reaches a write outside the process, or a kind of write outside the process the act makes itself. |
| Generated code | A method whose source, by the PDB, is under `obj/` or `bin/`, ends in `.g.cs`, `.generated.cs` or `.designer.cs`, or is a `.cshtml`. It is never an act. |
| It throws | A `throw` of anything but an argument exception, `UnreachableException`, `NotImplementedException` or `NotSupportedException`. A rethrow is not one. |

Sites are at the act's method, and for slice scatter at the thing's type.

**Where acts are declared, the rules' own count is the measure.** `MeasuredRules.RulesReportTheActFacts`.
DD0032 says what DD0024 to DD0027 counted, the compiler writes it to the error log the package
turns on, and `--errorlog` puts it in the facts for `acts.unreturned-change`,
`acts.unstated-outcome`, `acts.write-spread` and `acts.mixed-concern`. The order is build, then
`facts --errorlog <dir>`, then the build whose diagnostics are read. What follows is the command's
own reading, which stands for proposed acts and wherever no log has a count.

These read less than the rules do. A call on a collection is not read, because what it was called
on is not in the instruction, and a field passed by `ref` is not read as written. An act the
rules report may be no site here.

**The tolerance gap is arithmetic on declared numbers.** Each dependency succeeds with probability
`uptime × (1 − transient error)`, with the error squared where the act or a decorator of its
contract calls Polly or the Microsoft resilience types. An act succeeds when all its dependencies
do. On the defaults one unretried dependency is 98.95% and two are 97.91%, against 99.9%
required, and the finding ends `on default inputs`. A retry configured where this does not read,
a transaction, an outbox and a queue are not seen. A [declarations file](declarations-input.md)
gives each store and integration its own uptime and says which clients retry on their own.

**What a host wires is read too.** `MeasuredRules.WiringIsRead`. A retry or a record added at
startup is in no act and no decorator. It is a call to one of these, from anywhere among the
assemblies read, to a method of an assembly that was not read:

| Wiring | Kind of write it covers | As |
| --- | --- | --- |
| `AddStandardResilienceHandler`, `AddResilienceHandler`, `AddStandardHedgingHandler`, `AddPolicyHandler`, `AddTransientHttpErrorPolicy` | the network | retry |
| `EnableRetryOnFailure`, `CreateExecutionStrategy`, an Aspire `Add...DbContext` | a database | retry |
| a client under `Azure.`, `Amazon.` or `Google.Cloud.` | a cloud service | retry, without being told to |
| `AddAspNetCoreInstrumentation`, `UseSerilogRequestLogging`, `UseHttpLogging`, `UseW3CLogging` | the response | record |
| `AddHttpClientInstrumentation`, `AddGrpcClientInstrumentation` | the network | record |
| `AddEntityFrameworkCoreInstrumentation`, `AddSqlClientInstrumentation`, `AddRedisInstrumentation`, Npgsql's `AddNpgsql` on a tracer, an Aspire `Add...DbContext` | a database | record |
| `AddApplicationInsightsTelemetry`, `UseAzureMonitor` | the response, the network, a database, a cloud service | record |

Wiring found in an assembly covers the assemblies that reference it, which are the hosts that use
it, and everything those reference. A dependency is retried where every kind of write reached
through it is covered, and an act is observed where every kind of write it reaches is.

This is generous in three ways, and each is a way to read too few sites. A library two hosts
share reads as covered when one of them wires a thing. What a registration was configured to do
is not read, so a handler with its retry turned off counts. And a cloud client retries what it
judges safe to retry, which is not every call. A file, another process and a change to the act's
own state are covered by no wiring.

**The gap is said in two more numbers**, over the same acts:

| Measure | A site | What it says |
| --- | --- | --- |
| `acts.unretried-dependency` | An act with a dependency nothing retries. | A retry is missing. Adding one may close the gap. |
| `acts.inline-dependencies` | An act that falls short with every dependency retried. | No retry closes it. A dependency has to leave the act. |

On the defaults two inline dependencies, both retried, are 99.88% against 99.9% required, so the
second measure is "acts with two or more dependencies inline" until the numbers are declared.

A tolerance on one is a decision like any other:

```yaml
  - key: ActsReturnWhatTheyChange
    statement: "Every act returns what it changed"
    tolerance: acts.unreturned-change max 0.1 Shop.
```

## Format: `ddfacts 1`

Text, one record per line, fields separated by a tab. The first line is exactly `ddfacts`, a tab
and `1`. A line that is not understood is skipped, so a newer host may say more than an older
reader knows. A file whose first line is anything else is not a facts file and supplies no facts.

| Record | Fields | Meaning |
| --- | --- | --- |
| `baseline` | label | The sites were compared with a baseline, named here. Without this line there is none. |
| `decide` | measure, text | What to do about a site of the measure. It is the design-change half of every message. |
| `source` | assembly, algorithm, checksum, path | One source file the assembly's facts were computed from. |
| `measure` | measure, assembly, sites, opportunities, unknown | One measure in one assembly. |
| `site` | measure, assembly, `new` or `base`, symbol, finding | One site the measure counts. |

- **measure** is an id such as `seam.unused-members`. A decision's tolerance names the same id.
- **assembly** is the assembly name, compared exactly.
- **sites**, **opportunities** and **unknown** are whole numbers. The measure's value is sites over
  opportunities, between 0 and 1 (`MeasuredRules.MeasuredRuleCountsSitesOverOpportunities`).
  Unknown is what the host could not decide: it is shown beside the value and never counted as
  zero.
- **symbol** is a documentation comment id, `M:Consumer.IOrders.Archive(System.Int32)`.
- **finding** is the first sentence of the message, without a full stop.
- **`new`** means the site is not in the baseline; **`base`** means it is. With no baseline every
  site is `new`.
- **algorithm** is the compiler's name for the file's checksum algorithm, `Sha256` or `Sha1`, and
  **checksum** is that checksum in lower-case hexadecimal. **path** is the file's full path with
  `/` as the separator.

```text
ddfacts	1
decide	seam.unused-members	remove the member, or call it
source	Consumer	Sha256	9f2c…	/work/src/Consumer/Orders.cs
measure	seam.unused-members	Consumer	1	3	0
site	seam.unused-members	Consumer	new	M:Consumer.IOrders.Archive	'IOrders.Archive' is called from nowhere in the solution
```

## Staleness

`MeasuredRules.StaleFactsAreUnknown`. Facts describe the text the host read. The `source` records
are how the analyzers know whether that is still the text being compiled, and the checksum is the
one the compiler already holds for each file, so checking it costs nothing while typing.

- **A site** is reported only when the file its symbol is declared in has the checksum the facts
  recorded. In a changed file it is unknown and is not reported.
- **An assembly's value** is unknown while any of its files is changed, added or removed since the
  facts were computed. DD0030 is then not reported, and DD0031 says the facts are stale.
- Files a build wrote are left out on both sides: anything under `obj/` or `bin/`, and `*.g.cs`
  and `*.generated.cs`.

A site is checked against its own file only. A change in another file can make it untrue, and it
stays shown until the host has read that change. A resident host closes that gap in about the time
it takes to recompute.

## What version 1 does not carry

- Summaries of what the methods of other assemblies write, which the act rules would need to follow
  a write across a project boundary.
- Excused sites. A site whose symbol carries `[DesignDecision]` is not reported, and it is still
  in the count the host wrote.
- A scope smaller or larger than an assembly.
