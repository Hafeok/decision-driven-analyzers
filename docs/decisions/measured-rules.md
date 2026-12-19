---
set: measured-rules
namespace: ddd-analyzers
source-draft: ADR-A19
decisions:
  - key: MeasuredRuleCountsSitesOverOpportunities
    statement: "A measured rule has a measure id and version, what one site is and what one opportunity is. Its value is sites divided by opportunities, between 0 and 1. A site or opportunity the rule could not decide is unknown and is counted apart, never as zero. A site excused by DesignDecision is counted as excused and stays in the count shown"
  - key: ToleranceIsOnADecision
    statement: "A decision may carry a tolerance: a measure id, max or min with a number between 0 and 1, and a scope that is an assembly name or a prefix of assembly names. The interim front matter carries it on one line, tolerance: <measure> max|min <number> [<scope>], and the ledger export carries it once its format has a predicate for it; a ledger input that has none reads as it does today. It belongs to the version, so a changed tolerance needs its own acceptance. The generator carries it on the decision type as a constant, which is where a rule reads it. A tolerance line that cannot be read is DDGEN0007, an error. Only a tolerance on an accepted decision binds. Where several accepted tolerances cover one measure and assembly, the tightest applies"
  - key: SeverityComesFromTheTolerance
    statement: "A measured rule has no severity of its own. With no tolerance covering the assembly its sites are hidden and still counted. With an unaccepted tolerance each site is a warning that says so. With an accepted tolerance of zero each site is an error (DD0029) and the assembly is not reported again. With an accepted tolerance above zero, or a minimum, each site is information and the assembly is reported once, as an error (DD0030), when its value is outside the tolerance. This is the threshold decision RuleTiers.Tier3NeverGatesWithoutBaseline and WholeGraphReport.NothingGatesUntilBaselineDecision ask for, and a rule with a fixed tier under RuleTiers.ThreeTiers is not a measured rule"
  - key: FactsArriveAsAnAdditionalFile
    statement: "What one compilation cannot see reaches a rule as facts in an AdditionalFile carrying DdFacts metadata: values per measure and assembly, sites by documentation id, what to decide about a site of each measure, and the files they were computed from. The format is ddfacts 1, line-based and tab-separated, in docs/rules/facts-input.md; summaries of what the methods of other assemblies write are not in version 1. The package passes DdFactsFile, by default decision-driven.ddfacts in the project's intermediate directory, when it exists. The analyzers read facts and never compute them, do no I/O of their own, and never start a process. For the measures a fact file supplies, this stands beside WholeGraphReport.WholeGraphMetricsAreCiTool: the report tool or another host computes, the analyzer reports"
  - key: StaleFactsAreUnknown
    statement: "The facts name every source file of an assembly they were computed from, with the checksum the compiler holds for it and that checksum's algorithm, SHA-256 unless the project says otherwise. Files a build wrote are left out. A site at a symbol in a file whose checksum does not match the text being compiled is unknown and is never reported as a finding. While any file of the assembly is changed, added or removed since the facts were computed, the assembly's value is unknown and DD0030 is not reported on it"
  - key: NewSitesAreErrorsOverTolerance
    statement: "The facts name the sites present at the baseline commit. When a scope is outside an accepted tolerance above zero, a site that is not in the baseline is an error and a site that is in it is a warning. With no baseline in the facts every site is a warning and the scope is reported once"
  - key: MissingFactsAreSaid
    statement: "DD0031: a compilation in which an accepted tolerance covers a measure, and the facts supplied have no value for that measure in that assembly or are stale, is an error that names the decision and the measure. It is an analyzer diagnostic and not a build-target check, because only the compilation knows which tolerances are accepted. Levels that were not checked are never passed silently"
  - key: MeasuredRulesTakeTheDecisionQuestion
    statement: "A measured rule's message follows DiagnosticMessages.MessageAsksTheDecisionQuestion and names the measure, the value where it has one, and the decision whose tolerance it was read against"
---

Interim set file (decisions-as-types, InterimFrontMatterUntilExport). No `accepted-by`: every decision here is unaccepted until a holder with accept-decision accepts it in the ledger. Narrative: docs/drafts/ADR-A19-*.md.
