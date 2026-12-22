# ADR-A19: Measured rules: severity from a tolerance, whole-graph facts through the compiler

**Status:** Proposed
**Date:** 2026-12-19
**Deciders:** Emil

Where this narrative and the decision file disagree, the decision file governs. The keys are in
`docs/decisions/measured-rules.md`.

## Context

ADR-A01 gives every rule one tier, and with it one severity. That fits a rule whose answer is yes
or no. It does not fit a design property that a codebase holds to a degree: the share of acts that
write more than one thing, the share of a contract's uses that still branch on kind. For those, how
much is tolerable is a decision a person accepts, and it differs between a new product and one
being brought under the rules.

ADR-A12 keeps whole-graph metrics in the report tool, because an analyzer sees one compilation.
That is still true of the analyzer. It is no longer enough for the reader of the diagnostics. An
agent writing code converges on a constraint only if it is told while it writes, in the place it
already reads, which is the compiler's output. A number in a report produced after the build is
read by whoever opens the report.

The ruling this narrative implements: every level reports through Roslyn, so the feedback is
picked up while the work is done.

## Decision

**A measured rule counts sites over opportunities** and reports a value between 0 and 1. What it
could not decide is *unknown*, counted apart and never as zero. An excused site stays in the count
that is shown.

**The tolerance is on a decision.** A decision may carry a measure id, `max` or `min`, and a scope.
Only an accepted tolerance binds, and where several cover one assembly the tightest applies.

**Severity comes from the tolerance, not the rule.**

| Tolerance covering the assembly | Each site | The assembly |
| --- | --- | --- |
| None | Hidden, and counted | Nothing |
| On an unaccepted decision | Warning, saying so | Nothing |
| Accepted, zero | Error | Nothing more is needed |
| Accepted, above zero | Information | Error when the value is outside it |

This does not loosen ADR-A01. A rule with a fixed tier keeps it. A measured rule is the gating
form `Tier3NeverGatesWithoutBaseline` already allows: it gates only by a decision that states the
threshold.

**Facts arrive as an additional file.** What one compilation cannot see is computed outside it, by
the report tool or by another host, and handed to the analyzers as an `AdditionalFile` with
`DdFacts` metadata: values per measure and scope, sites by documentation id, and summaries of what
the methods of other assemblies write. The analyzer reports a fact at the declaration it is about.
It never computes one, reads no other file and starts no process.

**A stale fact is unknown.** The facts carry, for every source file of an assembly, the checksum the compiler already holds for it. The
analyzer compares that with the text it is compiling, and a fact that does not match is not
reported. A wrong diagnostic teaches the reader to ignore the right ones; a missing one is
recovered at the next refresh.

**New sites are the errors.** With an accepted tolerance above zero, no single site is the one too
many. The facts therefore name the sites present at a baseline commit. When the scope is outside
its tolerance, a site that is not in the baseline is an error and one that is in it is a warning.
The change that pushed the value over is the one that is refused, and code that was already there
does not block unrelated work.

**The facts come from built assemblies.** `decisiondriven-report facts` writes the file, reading
assemblies as metadata the way the report does. The checksum of each source file is already in the
portable PDB, put there by the compiler, so the command hashes nothing and reads no source. A
resident host over a live workspace was the other candidate. It would be fresher by one build and
would bring MSBuild and the workspace layer into the tool, with the SDK resolution that goes with
them; the facts say which files they still hold for, so one build behind is visible and not wrong.
The first measure written is `seam.unused-members`: the interface members nothing calls.

**The seam is measured as a cost against the best found.** An interface settles something once and
leaves the rest to each caller. `seam.excess` counts both in the same units and searches a few
nearby structures for a lower total: without the members nobody calls, and split by the roles its
callers fall into. The value is how far the interfaces of an assembly are above what was found.
`seam.uncut-interfaces` is the other side, a seam bought before there are two things on either side
of it. Both are projections of an untested claim, that the size of a seam predicts its cost, and
the page says what the count leaves out.

**Missing facts are said** (DD0031). A build in which an accepted tolerance needs facts and
none were supplied fails and names the measure.

**Single responsibility is measured as well as ruled.** DD0024 to DD0027 say, at an act, that it
does not return what it changed or writes two things. They cannot say what share of an assembly's
acts do, because the denominator, the acts that write, is nobody's finding. The facts command
counts both from what was built, as five measures: unreturned change, write spread, mixed
concern, unstated outcome and slice scatter. A decision sets a tolerance on a measure and the
measured rules report against it, so a codebase that is not there yet can hold its share and
refuse new sites, where the act rules alone would be all or nothing.

The measures read a built assembly, and it keeps less than a compilation does. What a collection
call was made on is not in the instruction, and neither is whether a field passed by reference
was written. So the measures count fewer writes than the rules report, and on a real solution the
two agreed on about half of the unreturned changes each found. The rule is the precise reading
where acts are declared; the measure is the one that needs no declaration and has a denominator.

**Two more measures close the set: unobserved acts and the tolerance gap.** They are the two
cross-cutting categories seen from the side of what is missing, where mixed concern sees them in
the wrong place. An act is observed when it, or a decorator of its contract, records what it did.
The tolerance gap is arithmetic: every store and integration an act needs inline has an expected
uptime and a transient error rate, an act succeeds when all of them do, and the product is held
against what an act must meet. The numbers are defaults (99.95%, 1%, 99.9%) until declared, a
worse outcome being the safer one to design for, and a finding on defaults says it is.

On the defaults one unretried dependency is 98.95%, below the 99.9% an act must meet. So until
retries are visible or the numbers are declared, the measure reads close to every act that calls
a store. That is the arithmetic saying an unretried call does not meet the target, and it is also
the measure not seeing a retry that a client library or a handler was configured with elsewhere.

**The inputs are declared, not passed.** One uptime for everything, a slice by namespace depth and
observability by prefix were options on a command line, and a command line is not where a
decision is kept. A declarations file says them and cites its decision: each store and
integration by name with the types that reach it, its uptime and whether its client retries;
slices; the solution's own observing and retrying types; the three numbers. Naming a store also
opens the closed catalogue of writes, so a data library the catalogue does not know is counted.
An uptime that nobody validated is used only where it is lower than the default, because a
published figure is a promise and designing for the worse outcome is the safer error
(`MeasureInputsAreDeclared`).

**Wiring is read, because that is where the retry is.** On real solutions the tolerance gap read
every act with a dependency, and the reason was the reader: a resilience handler on every HTTP
client and a provider's retry on failure are added once at startup, and instrumentation the same
way. They are now read as a closed list of registration calls, each covering a kind of write, and
they cover the hosts that use the assembly they were found in and what those reference. On a
solution that wires resilience and instrumentation at its host the tolerance gap fell from every
act with a dependency to one in seven, and unobserved acts from two thirds to under a third. The
gap is also said apart in two numbers, because they ask for different work: a dependency nothing
retries wants a retry, and an act that falls short with everything retried wants a dependency
taken out of it (`WiringIsRead`).

**One classification.** The act measures were read from built assemblies and the act rules from
source, and on a real solution each found twelve unreturned changes of which six were the same. A
tolerance would have gated on a number the rule did not agree with. Three ways were weighed: teach
the assembly reader more, which narrows the gap and never closes it; have the generator embed the
counts, which puts method names into shipped assemblies; or have the rules say their own count.
The last was chosen. Each act rule now examines a type into a count and reports from it, DD0032
runs the same code and says the count as information, the compiler writes it to its error log,
and the facts command reads it there. The compiler's error log carries information and drops
hidden findings, which is why the count is information. The cost is that these four measures
exist only where acts are declared; the command's own reading remains for proposed acts
(`RulesReportTheActFacts`).

**Three readings were wrong on real solutions and are corrected.** A Razor view's compiled class
was proposed as an act: generated code is now left out, by the source the PDB names. A solution
with its own logger read as having no mixed concern: a type called a logger is observability, and
others can be named. And a slice was a namespace, so a feature with sub-namespaces read as
scattered: a slice is now one level under the assembly's root namespace, with the depth a setting.

## Alternatives considered

- **Keep whole-graph measures in the report only.** Rejected by the ruling above: the report is
  read after the work, and the constraint has to be met during it.
- **Let the analyzer load the other assemblies itself.** Rejected: an analyzer that does I/O is
  slow on every keystroke, behaves differently in an IDE and in a build, and RS1035 forbids it.
- **An `.editorconfig` severity per measure.** Rejected: that is a tolerance nobody accepted, and
  DD0008 exists to refuse it.
- **Fail every site when a scope is over its tolerance.** Rejected: it blocks work unrelated to
  the change that caused it and gives the author nothing to act on.
- **Trust facts without a hash.** Rejected: a fact about a file that has since changed is a wrong
  diagnostic with a location on it.

## Consequences

- The ledger input gains an optional tolerance, and `docs/rules/ledger-input.md` records it. A
  ledger without one reads as it does today.
- The package gains a `DdFacts` item and a build check. The facts schema is versioned and is part
  of the package's public surface.
- The classification of writes (ADR-A18) is shared with whatever computes the facts, so a count
  from the analyzer and a count from the host are the same count.
- The first measured rules are the ones in ADR-A18. Under a tolerance of zero they behave as
  ordinary error rules, which is the form that works with no facts at all.
- Calls into other assemblies stay unknown until the facts carry summaries for them.
- The build remains the verdict. An IDE shows the same diagnostics from the same facts, and a
  continuous-integration build repeats them from fresh ones.
