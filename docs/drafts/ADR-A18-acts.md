# ADR-A18: An act writes one thing and returns it (DD0024 to DD0028)

**Status:** Proposed
**Date:** 2026-12-19
**Deciders:** Emil

Where this narrative and the decision file disagree, the decision file governs. The keys are in
`docs/decisions/acts.md`.

## Context

"A class should have one reason to change" cannot be checked by a compiler, and so it is argued in
review and decided differently each time. The same idea can be stated in a form that can be
counted. A unit of code is an act. An act may read anything it needs. It writes exactly one thing.
It returns what it changed, inside a result that says how it ended: succeeded, refused or failed.

Three things follow from that statement without being prescribed.

- **Vertical slices.** The acts that write one thing, and what they read, are a slice. A horizontal
  layer shows up as many things written through one type, which is what the rule reports.
- **Cross-cutting concerns as their own acts.** The things a domain act changes are the process.
  Everything else falls in two categories. *Observability* tells what the act did: it reads the
  act's result and writes a record of it. *Tolerance for success* is how much failure against a
  data store or an integration is survived, and by what mechanism: retry, timeout, fallback, a
  transaction. Each is one thing written, so each is an act around the domain act, as a decorator
  or a pipeline behaviour, and not a statement inside it.
- **Visible dependencies.** When every act returns what it changed, what a later act depends on is
  in its arguments rather than in a field somebody else mutated.

Nothing here declares where acts are. `[DomainModel]` names the values; the code that changes them
has no name, and a rule about acts that ran everywhere would report every setter in a host.

## Decision

**Acts are declared, as the model is.** `[assembly: Acts("Product.Orders", typeof(<Set>.<Key>))]`
names a namespace whose non-private ordinary methods are acts. `[assembly: ActResult(typeof(Result<>),
typeof(<Set>.<Key>))]` names a type that states an outcome. An assembly that declares no acts has
none, and every rule below is silent in it. A type nested in another has no acts either: it is the
mechanism of the type around it.

Three refinements came from declaring acts across a whole solution that was not written with them
in mind. `bool TryRead(key, out value)` was nearly half of everything reported, and it is a read
whose result is in two parts, so a `bool` method returns its `out` parameters with it. Nested
writers, cursors and buffers were reported for changing their own state, which is all they are for.
And a thing was counted with its parts: an endpoint that set a header and wrote a body wrote
"two things", the response and its header dictionary. The thing is now what the act holds, the
parameter or the field, and not the innermost object the write happened to land on.

**One classification of writes** (`WritesAreClassifiedOnce`). A write is an assignment to instance
state through `this` or through a parameter, a change to a held collection by DD0019's test, a call
to a member the consumer names in the MSBuild list `ArchWritingMembers`, or a call to a private
method of the same type already classified as writing. A call into another assembly that is not named is
*unknown*. Unknown is never read as "does not write": a rule that treated it so would pass exactly
the code it cannot see.

**The rules.**

| Id | Tier | Reports |
| --- | --- | --- |
| DD0024 | 1 | An act that changes something it does not return: a write through a parameter, an `out` or `ref` parameter, or a write to its own state from a method returning `void`, `Task` or `ValueTask` |
| DD0025 | 1 | An act that throws, or writes and returns a value, and does not return a declared result type |
| DD0026 | 2 | An act, or a type's acts together, writing more than one thing |
| DD0027 | 2 | A domain act carrying observability or tolerance inline, and a concern that writes a domain thing |
| DD0028 | 2 | A write to anything but the transaction's own store between its start and its commit |

DD0024 and DD0025 are tier 1 because each reads one method body and one signature, and both
questions have one answer. DD0026 to DD0028 are tier 2: what counts as a thing, a concern and a
store rests on names the consumer supplies, and a list of names is a heuristic however carefully
it is kept.

**A transaction is the scope.** A transaction is a solution to the tolerance problem and is used
when success has to be ensured: everything inside it is executed together, and if one part fails it
all fails and is reverted. That is why writes inside one transaction count as one thing for DD0026,
and it is also the limit: a transaction can revert only what its own store can roll back. It is
therefore scoped to one data store or integration, and DD0028 reports a write to anything else
inside it. The two answers are an outbox, where the message is a row in the same transaction and is
sent afterwards, and a compensating act, which is a new act with its own result and not a revert.

**Validation and authorisation are the act's own refusal.** They read and decide whether the act
proceeds. They are not a concern around the act, and DD0027 does not report them.

**A write outside the process is a write** (`OutsideWritesAreWrites`). [PROPOSED] The rules read
changes to state in the process, so an act that only writes a file or sends a request was asked
nothing, and once the rules' own count became the measure it was not counted either: on a real
solution the rules saw 47 writing acts where the reading of the built assemblies saw 209. The
rules now read the same closed list of calls the proposal of acts reads. Such a call makes the
act one that writes; it is not a thing, since what it changed has no type here. What it does not
reach is a write behind a contract whose implementation is in another compilation.

**Acts are also listed one method at a time, and the list can be proposed.** A namespace holds
acts and the mechanism they are written with side by side: the buffer, the cursor, the builder.
Declaring a namespace asks all of them to return what they changed, and across a real solution
most of what was reported was mechanism. Whether a method is an act is a property of the method.
Work is handed to it from outside, and it changes something that outlives the call. Both can be
read from what was built: a method on a boundary (called from another assembly, implementing a
contract, handed over as a delegate, or called by nothing that was read) that reaches a write
outside the process. `decisiondriven-report acts` proposes those, as a list of documentation ids.
A list cites a decision before it declares anything, so the proposal changes no build, and the
person who adds the line has read what it names.

The reading errs in two known directions. A call through a contract reaches every implementation
that was read, so a method that only reads through a contract is proposed when some
implementation of that member writes. And the writes are a closed list of framework calls, so a
write through a library this does not know is missed. Both are why the output is a proposal.

## Alternatives considered

- **Infer acts from names** (`*Handler`, `*Service`). Rejected: a naming convention is a decision
  nobody filed, and DD0005 exists because names drift.
- **Run on every method.** Rejected: outside declared act namespaces a void method that sets a
  field is ordinary code, and the rule would be answered with suppressions.
- **Treat a call into another assembly as not writing.** Rejected for the reason DD0019 treats an
  unknown call on a held collection as a write: a false negative costs the property the rule exists
  for.
- **A fixed result type shipped by this package.** Rejected: the package is development-time only
  (`TwoPackages.DevelopmentTimeOnly`) and never appears in a consumer's runtime output.
- **Let a transaction span stores.** Rejected: nothing reverts the second store when the first
  commits and the second fails, so the scope would promise what it cannot do.

## Consequences

- A consumer adopts the set by declaring act namespaces and a result type. Until then nothing
  runs, and the rule pages say so.
- Orchestration becomes visible: a method that calls several acts and writes nothing itself is not
  reported, and one that also writes is.
- Queries are outside the set. An assembly of mostly reads has few acts, and the measured form of
  these rules (ADR-A19) shows that count beside the value.
- DD0016 and DD0017 already report two kinds of residual a contract leaves to its callers. They
  stay as they are.
- Writes through reflection, `dynamic` and library internals are not seen. DD0020 closes `dynamic`
  in layered projects; the rest reads as unknown.
