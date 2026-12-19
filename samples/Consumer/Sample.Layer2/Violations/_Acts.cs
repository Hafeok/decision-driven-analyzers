#if DD_SAMPLE_VIOLATIONS
// Not a violation: the scaffolding the act violations need. The act rules run only in a namespace
// an assembly has declared to hold acts (Acts.ActsAreDeclared), and this declares one. The
// namespace is Sample.Layer2.Violations.Orders because the files that declare it live in
// Violations/Orders/, which is what DD0022 asks.
//
// This file declares no namespace and no type, so DD0022 has nothing to report on it.
[assembly: global::DecisionDriven.Acts("Sample.Layer2.Violations.Orders", typeof(global::DecisionDriven.Ledger.DddAnalyzers.Acts.ActsAreDeclared))]

// The type an act returns to say how it ended (Acts.ActResultIsDeclared). DD0025 is silent until
// one is declared. It is declared in Violations/Orders/DD0025.cs.
[assembly: global::DecisionDriven.ActResult(typeof(global::Sample.Layer2.Violations.Orders.Outcome<>), typeof(global::DecisionDriven.Ledger.DddAnalyzers.Acts.ActResultIsDeclared))]
#endif
