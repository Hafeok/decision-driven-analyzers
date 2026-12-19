# Session close-out: acts and measured rules

19 December 2026. Started on `main` at `cae65f3`. Nothing is merged and no tag is cut: the work is
a stack of ten pull requests, each based on the one before, and every decision in it is unaccepted.
The plan is #141.

## Pull requests

| PR | Issue | What |
| --- | --- | --- |
| #142 | #141 | Decision sets `acts` (ADR-A18) and `measured-rules` (ADR-A19) |
| #144 | #143 | `[Acts]` and `[ActResult]`, generated, with their DD0007 checks |
| #146 | #145 | DD0024, an act returns what it changed |
| #148 | #147 | DD0025, an act states its outcome |
| #150 | #149 | DD0026, an act writes one thing |
| #152 | #151 | DD0027, concerns stay out of domain acts |
| #154 | #153 | DD0028, a transaction reaches one store |
| #156 | #155 | A tolerance on a decision, DDGEN0007 |
| #158 | #157 | The facts file and the measured rules DD0029 to DD0031 |
| #160 | #159 | `decisiondriven-report facts` and the measure `seam.unused-members` |

`ci` is green on #142 to #158. #160 was running when this was written.

## Ids

`DD0024` to `DD0031` and `DDGEN0007`, all registered in `AnalyzerReleases.Unshipped.md`. `DD0021`
stays reserved. The next free ids are `DD0032` and `DDGEN0008`. `DDBUILD0003` was named in the
first draft of `MeasuredRules.MissingFactsAreSaid` and is not taken: the check became DD0031,
because only the compilation knows which tolerances are accepted.

| Id | Tier | What |
| --- | --- | --- |
| DD0024 | 1 | An act changes something it does not return |
| DD0025 | 1 | An act does not state its outcome in its result |
| DD0026 | 2 | An act writes more than one thing |
| DD0027 | 2 | Observability or tolerance written inline in a domain act |
| DD0028 | 2 | A write to a second store inside a transaction |
| DD0029 | measured | A site a measure counts, at the severity the tolerance gives it |
| DD0030 | measured | An assembly outside an accepted tolerance |
| DD0031 | measured | An accepted tolerance with no current facts |
| DDGEN0007 | generator | A tolerance line that cannot be read |

## Test counts

| | Total |
| --- | --- |
| Before, from the previous close-out | 672 |
| After DD0025 (#148) | 749 |
| After DD0026 (#150) | 777 |
| After DD0027 (#152) | 797 |
| After DD0028 (#154) | 812 |
| After the tolerance (#156) | 826 |
| After the measured rules (#158) | 841 |
| After the facts command (#160) | 852 |

The packaged samples check reports 29 ids and DDBUILD0001 once; the conforming build is silent.
It passes with `CI=true` as well, which is the build that maps source paths.

## Settings added

`ArchWritingMembers`, `ArchTransactionStarts`, `ArchObservabilityTypes`, `ArchToleranceTypes` and
`DdFactsFile`. The four lists are rewritten with `,` by the package targets, like
`ArchContractTypeAssemblies`, and each is tested through a real analyzer config file.

## Found on the way

- `IThrowOperation.Exception` is wrapped in an implicit conversion to `System.Exception`. The
  thrown type has to be read under the conversion, or every throw looks like the base type.
- A private method that calls itself made the callee walk modify a list it was enumerating. Fixed
  on #148 in its own commit.
- The placeholder code fix covers DD0001 to DD0003 only. The first rule pages here said otherwise
  and were corrected to "No fix is registered".
- A test that starts from a real generator run must not also supply hand-written marker
  attributes: the generated ones are then not the ones the rule finds.

## Questions for the maintainer

1. Are the tiers right: DD0024 and DD0025 as errors, DD0026 to DD0028 as warnings?
2. DD0025 does not count an argument exception, `UnreachableException`,
   `NotImplementedException` or `NotSupportedException` as an outcome. Everything else an act
   throws is a finding, `OperationCanceledException` included. Is that the list?
3. DD0026 counts things by type, and DD0028 compares stores by type. There is no declaration of
   aggregate roots or of stores. Is type enough to start with?
4. `ArchToleranceTypes` has no default. Only a retry loop is recognised without it.
5. The ledger export has no predicate for a tolerance. Its format is owned elsewhere, so a
   tolerance is readable from the interim front matter only.
6. A `max` and a `min` on one measure are not compared with each other.
7. The measured rules have no tier. The README table says "measured".
8. The facts are written by a command on the report tool, from built assemblies, and not by a
   separate resident host. They are one build behind, and say so. Is a host over a live workspace
   wanted as well?
9. `DdFactsFile` defaults to a file per project under `obj/`, and the command writes one file for
   the solution. Should the default move?
10. `seam.unused-members` treats an overload set as one member and an interface nobody calls as
    unknown.

## Deferred

- The seam and residual measure itself, of which unused members is the simplest part: contract
  size against what each caller takes, per use site.
- Tolerance gap and unobserved acts, which need expected uptime declared per store and integration.
- Summaries of what the methods of other assemblies write, so that the act rules can follow a
  write across a project boundary. `ddfacts 1` does not carry them.
- A sample for DD0030 and DD0031, which need an accepted tolerance and so cannot be in a
  repository whose sample decisions are never accepted.
- A baseline taken from a git ref. Today it is an earlier facts file.
