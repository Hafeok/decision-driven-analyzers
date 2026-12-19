---
set: acts
namespace: ddd-analyzers
source-draft: ADR-A18
decisions:
  - key: ActsAreDeclared
    statement: "Acts is a generated assembly-level attribute taking a namespace prefix and one decision type, matched and scoped exactly as DomainModel is (DecisionsAsTypes.DomainModelIncludesSubNamespaces). An act is an ordinary, non-private method of a type in a declared namespace. An assembly that declared none has no acts, and every rule in this set is silent in it"
  - key: ActResultIsDeclared
    statement: "ActResult is a generated assembly-level attribute taking a type and one decision type. It names a type whose value says how an act ended: succeeded, refused or failed. An open generic is named once and covers its constructions. An assembly may declare several"
  - key: WritesAreClassifiedOnce
    statement: "One classification decides what a method writes, and every rule in this set and the report tool read it. A write is an assignment, compound assignment, increment or decrement whose target is an instance field or property, reached through this or through a parameter, outside a constructor and an init accessor; the same state passed by ref or out; a call on a System.Collections collection reached that way, other than the reads DD0019 knows and the closed list of searching and copying members ActWrites names; a call to a member named by the MSBuild list ArchWritingMembers, wherever it was reached from; or a call to a private method of the same type already classified as writing. A call into another assembly that is not named is unknown, never a non-write"
  - key: ActReturnsWhatItChanged
    statement: "DD0024, tier 1: an act that writes through a parameter, declares an out or ref parameter, or writes its own instance state while returning void, Task or ValueTask, is reported. What an act changed is in what it returns"
  - key: ActStatesItsOutcome
    statement: "DD0025, tier 1: an act that throws, or that writes and returns a value, returns a declared ActResult type, directly or as the T of Task<T> or ValueTask<T>; a type deriving from or implementing a declared one is one. A throw counts in the act or in a private method it calls, unless it is a rethrow or throws ArgumentException or a type derived from it, UnreachableException, NotImplementedException or NotSupportedException. An act that writes and returns nothing is DD0024's finding and is not reported again. An act that neither writes nor throws is a read and is not reported. Silent until the assembly declares an ActResult"
  - key: ActWritesOneThing
    statement: "DD0026, tier 2: an act writes one thing. A thing is the type of the value whose field or property is written, or the type of the first argument to a member named by ArchWritingMembers, or of what it was called on when it takes none. Writes inside one transaction count as one thing (TransactionReachesOneStore); a transaction that writes a single type is that type. Two things written by one act are reported at the first write of the second, and the message names every thing written. A type whose acts together write more than one thing, none of them reported itself, is reported once, on the type"
  - key: ConcernsStayOutOfDomainActs
    statement: "DD0027, tier 2: an act that writes a thing does not also carry a cross-cutting concern inline. The concerns are two categories: observability (a call on a type named by dd_observability_types; the default is Microsoft.Extensions.Logging.ILogger, System.Diagnostics.Activity, ActivitySource and System.Diagnostics.Metrics.Meter and its instruments) and tolerance for success (a call on a type named by dd_tolerance_types, a catch clause around a call to a member named by ArchWritingMembers, or a loop that contains such a catch). A type that takes its own interface as a constructor parameter is a concern, not a domain act, and is reported instead when it writes a thing that is not its concern"
  - key: TransactionReachesOneStore
    statement: "DD0028, tier 2: between the start and the commit of a transaction, every call to a member named by ArchWritingMembers goes to the store the transaction was started on. A call to any other writing member inside it cannot be reverted with it and is reported; the answers are an outbox row in the same transaction or a compensating act. A transaction starts at a call named by ArchTransactionStarts, added to the defaults (DbContext.Database.BeginTransaction and DbConnection.BeginTransaction with their async forms, and the construction of System.Transactions.TransactionScope), and ends at its last call to Commit, CommitAsync or Complete, or at the end of the block or using statement it was started in"
  - key: ValidationIsTheActsRefusal
    statement: "Validation and authorisation are neither observability nor tolerance. They read, and they decide whether the act refuses, so they belong to the act and to the refused outcome of its result. DD0027 never reports them"
---

Interim set file (decisions-as-types, InterimFrontMatterUntilExport). No `accepted-by`: every decision here is unaccepted until a holder with accept-decision accepts it in the ledger. Narrative: docs/drafts/ADR-A18-*.md.
