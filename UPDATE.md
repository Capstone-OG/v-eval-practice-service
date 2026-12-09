## [10/12/2026] - Mock exam detail taxonomy for grouped history

- Extended mock answer detail DTO and handler with SkillId, DomainId, DomainName, DomainCode and SubjectName from existing Content answer keys. No schema migration or question-range assumptions. Missing taxonomy stays explicitly unknown in the UI.
- 87/87 backend tests passed, including handler taxonomy assertions. NuGet vulnerability lookup emitted NU1900 because nuget.org was unreachable.
- Local runtime: Practice API rebuilt with 0 warnings/errors, restarted on port 5261, Swagger returned HTTP 200. Refresh the mock history detail to load updated taxonomy.

- Fixed legacy 30-answer reviews: load all 120 exam questions, mark missing records separately, preserve saved grading. Live API verified 120 total / 30 recorded / 90 missing; FE checks passed and backend tests 88/88 passed.
