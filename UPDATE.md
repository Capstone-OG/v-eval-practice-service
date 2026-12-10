## [10/12/2026]

- Finish the pending develop merge while retaining incoming DAG, diagnostic, IRT/ZPD/BKT, class-group, payment and tutor changes and documentation from both branches.
- Mock exam detail keeps original attempt question count and saved answers only; no catalog-only questions are added. Preserve SkillId, DomainId, DomainName, DomainCode and SubjectName for FE grouping into four parts.
- Preserve recorded score, correct count and storage; HasRecordedAnswer is true for the saved answers returned.
- Original conflicting documentation and patches are backed up under .local_logs/practice-final-merge-backup.

- Verification: 112/112 backend tests passed. Isolated API build passed (0 errors; one existing CS8601 warning). All merge markers resolved. Commit and switch to TNhan/fix-mock-history; no push.
