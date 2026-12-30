# Phase 1 plan

## Problem

Replace email-based access requests with a local, auditable workflow. Every request starts with a direct manager. Production or Admin access also needs the application owner. Approval and rejection must respect assignment, separation of duties, terminal states and concurrent changes. Retries must not create duplicate requests. Phase 2 is out of scope until a change request arrives.

## Architecture

Next.js provides a responsive client for switching seeded identities, submitting requests and reviewing the inbox and audit history. An ASP.NET Core API owns validation, authorization and workflow decisions. EF Core persists to PostgreSQL. A demo identity header is deliberately a simulation and must be replaced by real authentication before deployment.

## Data model

Users have a nullable manager reference. Applications reference their owner. Access requests reference the requester and application, store the client ID, policy version, status, risk inputs, justification and a numeric version. Audit events reference requests and actors and record transitions and reasons. A unique client ID and foreign keys protect integrity. A concurrency token protects transitions.

## Implementation order

1. Establish the repository and plan.
2. Implement schema, seed data, workflow and API.
3. Build the request and approval interface.
4. Exercise the API against a relational database, including races, then build and review both applications.
5. Document setup, evidence, limitations and Git history.

## Testing

Use xUnit integration tests against PostgreSQL for standard and high-risk flows, rejection, authorization, idempotency, stale updates and simultaneous actions. Run builds and migrations and verify seeded data and demo flows. Record any environment limitations explicitly.

## Trade-offs

- Simulated identity keeps the assessment self-contained but provides no production authentication.
- An application-managed numeric version is portable and easy to expose to clients. Database concurrency checks protect writes.
- A single API and database keep state changes and audit events in one transaction. No external messaging is needed.

## Plan changes

The workspace was empty and inherited an unrelated parent Git repository. A separate repository was initialized in the workspace before implementation. Further changes will be recorded here.
