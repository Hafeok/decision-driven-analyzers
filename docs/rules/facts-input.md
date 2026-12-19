# Facts input: what the measured rules read

`MeasuredRules.FactsArriveAsAnAdditionalFile`. A measure over a whole solution cannot be computed
inside one compilation. A host computes it and writes a **facts file**; the analyzers read that
file and report what it says at the symbols it names (DD0029 to DD0031). The analyzers compute
none of it, do no I/O of their own and start no process.

This page is the reader contract, as `ledger-input.md` is for the ledger. The reader and the
writer are one file, `src/DecisionDriven.Analyzers/Facts/FactsFile.cs`, compiled into both the
analyzers and the facts host.

## How a facts file reaches the analyzers

As an `AdditionalFile` with `DdFacts` metadata. The package passes one by itself:

| Setting | Default | Effect |
| --- | --- | --- |
| `DdFactsFile` | `decision-driven.ddfacts` in the project's intermediate directory (`obj/`) | The facts file for this project. A file that is not there adds nothing. |

A consumer may pass more with `<AdditionalFiles Include="..." DdFacts="facts" />`. Several files
are read as one.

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
