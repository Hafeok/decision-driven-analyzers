; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
DDGEN0001 | DecisionDriven.Ledger | Error | Duplicate decision key in a ledger namespace
DDGEN0002 | DecisionDriven.Ledger | Error | Decision key does not match the key syntax
DDGEN0003 | DecisionDriven.Ledger | Error | Decision key changed between versions
DDGEN0004 | DecisionDriven.Ledger | Error | Unparseable line in the ledger export
DDGEN0005 | DecisionDriven.Ledger | Error | Decision key collides with a member the generator emits
DDGEN0006 | DecisionDriven.Ledger | Warning | Acceptance revoked on the acceptance node
DDGEN0007 | DecisionDriven.Ledger | Error | Tolerance on a decision cannot be read
DD0001 | DecisionDriven | Error | Reference does not point strictly downward, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0001.md)
DD0002 | DecisionDriven | Error | InternalsVisibleTo grants access to something that is not a test assembly, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0002.md)
DD0003 | DecisionDriven | Error | Service resolved at runtime outside the composition root, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0003.md)
DD0004 | DecisionDriven | Error | Mutable static state, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0004.md)
DD0005 | DecisionDriven | Error | Grab-bag name on an assembly or namespace, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0005.md)
DD0006 | DecisionDriven | Error | Public type outside the assembly's root namespace, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0006.md)
DD0007 | DecisionDriven | Error | Citation is not a generated decision, or is missing a required argument, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0007.md)
DD0008 | DecisionDriven | Error | Suppression of a DecisionDriven rule, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0008.md)
DD0009 | DecisionDriven | Error | Public interface, abstract class or delegate with no cited decision, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0009.md)
DD0010 | DecisionDriven | Error | Contract signature names a type from an undecided package, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0010.md)
DD0011 | DecisionDriven | Error | Contract parameter is a collaborator rather than data, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0011.md)
DD0012 | DecisionDriven | Error | Implemented member throws NotSupportedException, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0012.md)
DD0013 | DecisionDriven | Error | Naked primitive on a model or contract surface, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0013.md)
DD0014 | DecisionDriven | Error | Wrapper around one primitive is not a readonly struct with value equality, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0014.md)
DD0015 | DecisionDriven | Error | Implicit conversion between a model type and a primitive, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0015.md)
DD0016 | DecisionDriven | Warning | Flag argument on a model or contract member, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0016.md)
DD0017 | DecisionDriven | Warning | Type switch over a hierarchy nothing closed, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0017.md)
DD0018 | DecisionDriven | Error | Placeholder body in non-test code, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0018.md)
DD0019 | DecisionDriven | Error | Model type can be changed by its caller, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0019.md)
DD0020 | DecisionDriven | Error | Dynamically bound code in a layered project, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0020.md)
DD0022 | DecisionDriven | Error | Namespace does not match the file's folder, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0022.md)
DD0023 | DecisionDriven | Error | Namespaces reference each other in a cycle, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0023.md)
DD0024 | DecisionDriven | Error | Act changes something it does not return, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0024.md)
DD0025 | DecisionDriven | Error | Act does not say how it ended, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0025.md)
DD0026 | DecisionDriven | Warning | Act writes more than one thing, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0026.md)
DD0027 | DecisionDriven | Warning | Cross-cutting concern carried inside an act, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0027.md)
DD0028 | DecisionDriven | Warning | Write inside a transaction that cannot revert it, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0028.md)
DD0029 | DecisionDriven | Warning | Site counted by a measure under a tolerance, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0029.md)
DD0030 | DecisionDriven | Error | Measure outside the tolerance a decision set, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0030.md)
DD0031 | DecisionDriven | Error | No current facts for a measure under an accepted tolerance, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0031.md)
DD0032 | DecisionDriven | Info | What an act rule counted in this assembly, [documentation](https://github.com/Hafeok/decision-driven-analyzers/blob/main/docs/rules/DD0032.md)
