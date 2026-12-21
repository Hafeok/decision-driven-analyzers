---
set: sample-measures
namespace: ddd-analyzers-samples
decisions:
  - key: UnusedMembersStayLow
    statement: "In the sample assemblies no interface member goes uncalled"
    tolerance: seam.unused-members max 0 Sample.
  - key: ActsReturnWhatTheyChange
    statement: "In the sample assemblies every act returns what it changed"
    tolerance: acts.unreturned-change max 0 Sample.
---

The samples' own decision set, read only by the violating build (`samples/Consumer/Directory.Build.targets`). It exists to put a tolerance on a measure, so that the measured rule has something to report: DD0029 at `Sample.Layer1.INamed.Describe` and at `Sample.Layer1.Journal.Append`. It is never accepted, which is why that report is a warning and not an error.
