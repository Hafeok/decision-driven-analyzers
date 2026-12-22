# Acts input: how a list of acts is read and proposed

`Acts.ActsAreListed`, `Acts.ActsAreProposedFromWhatWasBuilt`. The act rules (DD0024 to DD0028)
ask their questions of acts, and an assembly says which of its methods are acts. It can say so by
namespace, with `[assembly: Acts(prefix, decision)]`, or one method at a time, with a **list of
acts**. This page is the reader contract for the list, and says how one is proposed.

The reader is `src/DecisionDriven.Analyzers/Rules/ActList.cs`, compiled into both the analyzers
and the command that proposes lists, `decisiondriven-report acts`.

## The format

```
ddacts 1
# a comment
decision Design.OrderActs
M:Shop.Orders.CloseOrder.Handle(Shop.Orders.Order)	called from another assembly; writes a database
M:Shop.Orders.FileArchive.Put(System.String)
```

| Line | Meaning |
| --- | --- |
| `ddacts 1` | The first line. A file without it is not a list. |
| `# ...` | A comment. |
| `decision <Set>.<Key>` | The decision that says these are the acts. |
| `M:...` | A method, by documentation id. What follows a tab is a note and is not read. |

**A list that cites no decision is a proposal and declares nothing.** The analyzers read it as if
it were not there.

A list does not change what can be an act. A listed method is an act when it is ordinary, not
private, and on a type that is not nested (`Acts.ActsAreDeclared`). A line naming anything else
declares nothing.

## How a list reaches the analyzers

As an `AdditionalFile` with `DdActs` metadata. Nothing is passed by default:

```xml
<ItemGroup>
  <AdditionalFiles Include="$(MSBuildThisFileDirectory)docs/decisions/acts/$(AssemblyName).ddacts"
                   Condition="Exists('$(MSBuildThisFileDirectory)docs/decisions/acts/$(AssemblyName).ddacts')"
                   DdActs="acts" />
</ItemGroup>
```

Several lists are read as one, and a list is read beside any `[Acts]` namespace. An assembly with
neither has no acts, and every act rule is silent in it.

## Proposing a list

```
decisiondriven-report acts --assembly <file-or-directory> [--assembly ...] [--out <directory>] [--within <contracts>]
                           [--declarations <file>]
```

It reads built assemblies, as the facts command does, and writes `<assembly>.ddacts` for every
assembly that has a proposed act, to `artifacts/acts` unless `--out` says otherwise. It restores
nothing, builds nothing and runs nothing. Exit code 0 is lists written, 2 a command line it could
not read, 1 nothing it could read.

A method is proposed when both hold.

| Condition | How it is read |
| --- | --- |
| It reaches a write outside the process | Through what it calls, and through every implementation that was read of a contract it calls. |
| It stands on a boundary | Another assembly calls it; it implements a contract that was read; it is handed over as a delegate; or nothing that was read calls it. |

A write outside the process is a closed list of framework calls, and whatever a
[declarations file](declarations-input.md) names as a store or an integration:

| What | Calls |
| --- | --- |
| The file system | `File`, `Directory`, `RandomAccess`, `FileInfo`, `DirectoryInfo` members that write, delete, move, create or copy. Opening a file is not counted. |
| The network | `HttpClient.Post*`, `Put*`, `Delete*`, `Patch*`; choosing `HttpMethod.Post`, `Put`, `Delete` or `Patch`, or constructing an `HttpMethod`; `Socket.Send*`. `SendAsync` is not counted, and neither is a GET. |
| The response | A setter or writing member of an ASP.NET Core response type. |
| Another process | `Process.Start`, `Process.Kill`. |
| A database | `ExecuteNonQuery*` on an ADO.NET command, `Commit*` on its transaction, `SaveChanges*` and `ExecuteSql*` in Entity Framework Core. |
| A cloud service | A writing member of a type under `Azure.`, `Amazon.` or `Google.Cloud.`. |

The act rules read the same list from source (`Acts.OutsideWritesAreWrites`), so a call on it
makes a declared act one that writes.

Each line of a proposed list carries its reason as the note: the boundary, what it reaches, and
how many contracts stand between the method and the nearest write. `through 1 contract` is a
method that hands something to a store.

**A method more than one contract from its write is written as a comment.** It reaches a write
only through another act, and where every service is behind a contract most methods do: across
six real solutions the share of methods on a boundary that reach a write ran from 4% to 33%, and
within one contract from 2% to 28%. The comment stays in the list so a person can uncomment the
one whose write is its own. `--within` sets the distance for a solution where one is wrong:
`--within 0` proposes only methods that write directly, `--within 2` reaches one service further.

## What a proposal gets wrong

- **A read through a contract.** A call through a contract reaches every implementation of that
  member. A method that only reads is proposed when one implementation of the member it reads
  through writes, for instance a source that spills to disk.
- **A write it does not know.** A write through a library that is not in the table is missed, and
  so is a write to a stream.
- **Methods are followed by name.** An overload set is one method, and all of its overloads are
  proposed together.
- **Overrides are not followed.** A call to a virtual method reaches the method named, not what
  overrides it.

That is why it is a proposal. Strike what is not an act, then add the decision line.
