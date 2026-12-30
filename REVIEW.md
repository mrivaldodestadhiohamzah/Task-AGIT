# Phase 1 review

## Findings and actions

| Severity | Finding | Action | Status and evidence |
| --- | --- | --- | --- |
| High | Concurrent creates could duplicate a request. | Enforce a unique client ID and replay only matching submissions after a unique violation. | Resolved. `ConcurrentDuplicateSubmissionProducesOneRequestAndOneAuditEvent` passes on PostgreSQL. |
| High | Concurrent decisions could overwrite each other or leave an orphan audit event. | Check the version and save the transition and audit event together. | Resolved. `ConcurrentDecisionsHaveOneWinnerAndOneAuditTransition` passes. |
| High | A caller could attempt another user's decision. | Resolve the demo identity on the server and check requester, assignment and stage. | Resolved for the simulation. Authorization and owner routing tests pass. |
| Medium | An owner could submit a high-risk request for their own application with no eligible owner. | Reject that submission and explain the restriction in the form. | Resolved. The owner inbox test checks the API rejection. |
| Medium | EF assembly versions differed in the test build. | Align the explicit relational runtime reference. | Resolved. The final solution build has zero warnings and errors. |
| Low | Next.js inferred the parent directory as its tracing root. | Set the frontend tracing root explicitly. | Resolved. The final production build completes without the warning. |
| Medium | Browser origin approval was denied during visual verification. | Stop browser automation and verify API CORS separately. | Open. Browser rendering and interaction were not verified visually. The production build and CORS integration test pass. |

## Verification evidence

On 2026-12-30, `dotnet build AccessHub.sln --no-restore` succeeded with zero warnings and errors. `dotnet test AccessHub.sln --no-build --no-restore` passed 8 tests with zero failures or skips against PostgreSQL 16. Tests created and migrated an isolated database. The migration was also applied to a separate local database, including the five users and two applications. EF reported no pending model changes.

`npm run typecheck` and `npm run build` succeeded in `frontend/`. The host lacked Docker, so Compose was not executed. A temporary local PostgreSQL runtime was used for the database checks.

## Security review and limitations

The demo header allows anyone with local API access to choose a seeded identity. This is intentional simulation and unsuitable for deployment. Server-side authorization still checks ownership, direct reporting, current stage and self-approval. Inputs are bounded, EF parameterizes queries, and the database enforces references, unique client IDs and valid status values. State and audit inserts share a transaction. Audit events have no edit or delete API.

The development password in Compose and the default connection string are public local-only examples. No real credentials are needed. Database administrators can modify audit rows directly. A deployed system needs authenticated identities, TLS, least-privilege database roles, protected audit storage and operational monitoring.

## Deferred work

Phase 2 awaits the official change request. Production identity, deployment hardening, large-list pagination and operational monitoring are outside the local assessment scope. Visual browser verification remains outstanding because of the origin approval denial.
