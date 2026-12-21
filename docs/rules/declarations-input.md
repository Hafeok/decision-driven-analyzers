# Declarations input: what a solution says about itself for the act measures

`MeasuredRules.MeasureInputsAreDeclared`. The `acts.*` measures need facts no assembly carries:
which types reach which store, how available that store is expected to be, what a slice is here,
which of the solution's own types observe or retry. A **declarations file** says them, in one
place that cites the decision behind them. This page is the reader contract.

The reader is `src/DecisionDriven.Report/Facts/Declarations.cs`. The file is read by
`decisiondriven-report facts --declarations <file>` and `decisiondriven-report acts --declarations <file>`.
The analyzers do not read it.

## The format

```
dddecl 1
# a comment
decision Design.MeasureInputs
store        orders   Shop.Data.IOrderStore   uptime 0.9999 validated retries
integration  mail     Shop.Mail.              uptime 0.999
slice        Shop.Orders
observes     Shop.Audit.AuditTrail
retries      Shop.Infrastructure.Again
uptime            0.9995
required-success  0.999
transient-error   0.01
```

Words on a line are separated by spaces or tabs. A line that cannot be read stops the command
with exit code 2 and is named.

| Line | Meaning |
| --- | --- |
| `dddecl 1` | The first line. A file without it is not a declarations file. |
| `# ...` | A comment. |
| `decision <Set>.<Key>` | The decision that says these are the inputs. |
| `store <name> <prefix> [uptime <n> [validated]] [retries]` | A data store. `<prefix>` is a type, or a namespace, whose members reach it. |
| `integration <name> <prefix> [uptime <n> [validated]] [retries]` | An integration. Read exactly as a store; the word is kept for the reader. |
| `slice <namespace>` | A namespace that is one slice, with everything under it. |
| `observes <prefix>` | A type or namespace that is observability. |
| `retries <prefix>` | A type or namespace that is tolerance: calling it means the act's dependencies are tried again. |
| `uptime <n>` | The expected uptime of every store and integration that declares none. |
| `required-success <n>` | What an act must succeed at. |
| `transient-error <n>` | The share of calls that fail and would succeed if tried again. |

A prefix fits a name that is equal to it or under it by whole segments: `Shop.Data` fits
`Shop.Data.Orders` and not `Shop.DataMart`. A prefix that ends in a dot fits whatever starts with
it. Where several fit, the longest is taken. Numbers are from 0 to 1.

## What each line does

| Line | Effect on the measures |
| --- | --- |
| `store`, `integration` | The contracts under the prefix are one named dependency in `acts.tolerance-gap`, however many there are. A call to a type under the prefix that was not read, whose member starts with a writing verb, is a write outside the process and is named by the declared name. That opens the closed catalogue of writes for a data library it does not know, in the proposal of acts too. |
| `uptime` on one | That dependency's uptime in the arithmetic, **only as far as it may be trusted**: see below. |
| `retries` on one | Its client tries again on its own, so its transient error is squared whether or not the act carries a retry. |
| `slice` | `acts.slice-scatter` takes a type's slice from the longest declared slice its namespace is under. A namespace under none is read as before: the root namespace and `--slice-depth` levels. |
| `observes`, `retries` | Added to what `acts.mixed-concern`, `acts.unobserved` and the tolerance arithmetic know as observability and tolerance. |
| the three numbers | Replace the defaults. An option on the command line replaces both. |

## An uptime nobody validated never raises the expectation

A declared uptime is somebody's expectation, and a published figure is a promise and not a
measurement. Until its line says `validated`, a declared uptime counts only where it is **lower**
than the default: the lower of the two is used. With `validated` it is used as said.

| Declared | Validated | Default 0.9995 | Used |
| --- | --- | --- | --- |
| none | | | 0.9995 |
| 0.999 | no | | 0.999 |
| 0.9999 | no | | 0.9995 |
| 0.9999 | yes | | 0.9999 |

A finding ends `on default inputs` only when nothing it was computed from was declared.

## A file that cites no decision

It is a proposal, as a list of acts without a decision is, and it is read all the same: measuring
is not declaring, and nothing is reported from a measure until an accepted decision sets a
tolerance on it. What a proposal cannot do is raise an expectation, which the rule above already
keeps. Whether the decision cited is accepted is not checked by the command.
