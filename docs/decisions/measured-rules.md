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
    statement: "A measured rule has no severity of its own. With no tolerance covering the assembly its sites are hidden and still counted. With an unaccepted tolerance each site is a warning that says so. With an accepted tolerance of zero each site is an error. With an accepted tolerance above zero each site is information and the assembly is reported once, as an error, when its value is outside the tolerance. This is the threshold decision RuleTiers.Tier3NeverGatesWithoutBaseline and WholeGraphReport.NothingGatesUntilBaselineDecision ask for, and a rule with a fixed tier under RuleTiers.ThreeTiers is not a measured rule"
  - key: FactsArriveAsAnAdditionalFile
    statement: "What one compilation cannot see reaches a rule as facts in an AdditionalFile carrying DdFacts metadata: values per measure and scope, sites by documentation id, and summaries of what the methods of other assemblies write. The analyzers read facts and never compute them, do no I/O of their own, and never start a process. For the measures a fact file supplies, this stands beside WholeGraphReport.WholeGraphMetricsAreCiTool: the report tool or another host computes, the analyzer reports"
  - key: StaleFactsAreUnknown
    statement: "Every fact names the files it was computed from and a SHA-256 of each. A fact whose hash does not match the text being compiled is unknown and is never reported as a finding"
  - key: NewSitesAreErrorsOverTolerance
    statement: "The facts name the sites present at the baseline commit. When a scope is outside an accepted tolerance above zero, a site that is not in the baseline is an error and a site that is in it is a warning. With no baseline in the facts every site is a warning and the scope is reported once"
  - key: MissingFactsAreSaid
    statement: "DDBUILD0003: a build in which an accepted tolerance covers a measure that needs facts, and no fact file was supplied, fails and names the measure. Levels that were not checked are never passed silently"
  - key: MeasuredRulesTakeTheDecisionQuestion
    statement: "A measured rule's message follows DiagnosticMessages.MessageAsksTheDecisionQuestion and names the measure, the value where it has one, and the decision whose tolerance it was read against"
---

Interim set file (decisions-as-types, InterimFrontMatterUntilExport). No `accepted-by`: every decision here is unaccepted until a holder with accept-decision accepts it in the ledger. Narrative: docs/drafts/ADR-A19-*.md.
