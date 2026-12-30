# Access Request Hub

Phase 1 of the Enterprise Fullstack Engineering Assessment. The local workspace supports simulated identities, access requests, manager and system owner decisions, and an audit timeline. Phase 2 is intentionally out of scope.

## Requirements

- .NET 8 SDK
- Node.js 20 or newer and npm
- PostgreSQL 16, or Docker with Compose for the included database service

## Run locally

From the repository root, start PostgreSQL with `docker compose up -d --wait`. The Compose service binds to `127.0.0.1:5432` and uses a public development-only password. If using an existing PostgreSQL instance, set `ConnectionStrings__Hub` to its connection string instead. The default is `Host=localhost;Port=5432;Database=accesshub;Username=accesshub;Password=accesshub_dev`.

```powershell
dotnet restore AccessHub.sln
dotnet run --project backend/AccessHub.Api --no-launch-profile -- --migrate
dotnet run --project backend/AccessHub.Api --no-launch-profile --urls http://localhost:5080
```

In a second terminal:

```powershell
Set-Location frontend
npm ci
npm run dev
```

Open [http://localhost:3000](http://localhost:3000). The API is at [http://localhost:5080/health](http://localhost:5080/health). The migration creates the database if the configured role has permission and inserts the demo users and applications. Run it again safely to apply outstanding migrations. For a different API URL, set `NEXT_PUBLIC_API_URL` before starting or building the frontend. Set `FrontendOrigin` on the API to allow a different frontend origin.

## Demo identities and flow

| Identity | Assignment |
| --- | --- |
| Alice | Requester, reports to Bob |
| Bob | Manager for Alice and the other demo users |
| Carol | CRM system owner |
| Dana | Finance Portal system owner |
| Erin | Auditor with read access to all requests |

Use the identity selector in the top bar. As Alice, submit CRM / Non-production / Read with a justification. Switch to Bob, open Approval inbox and approve. Alice can then see the final status and audit timeline in My requests.

For Production / Read, Bob's approval routes the request to Carol for CRM. For Finance Portal / Non-production / Admin, it routes to Dana. Reject at either stage with a reason to see the terminal rejection in the timeline. Erin can inspect all requests in Audit overview and has no automatic approval rights. Bob has no assigned manager and cannot submit requests. An owner cannot submit a high-risk request for their own application because no independent owner could approve it.

The client keeps the same request ID when retrying an unchanged submission after an error. For a concurrency demonstration, open the same pending request as Bob in two sessions and submit decisions with the same version. One succeeds and the other receives a conflict. The integration tests also exercise concurrent duplicate submissions and decisions.

## API

All `/api` routes except `GET /api/demo/users` require `X-Demo-User` with a seeded email, such as `alice@example.local`.

| Method | Route | Purpose |
| --- | --- | --- |
| GET | `/health` | Process health |
| GET | `/api/demo/users` | Seeded identities |
| GET | `/api/applications` | Applications and owners |
| POST | `/api/requests` | Create or replay a request |
| GET | `/api/requests?scope=mine` | Own requests |
| GET | `/api/requests?scope=inbox` | Assigned pending decisions |
| GET | `/api/requests?scope=all` | Auditor-only request list |
| GET | `/api/requests/{id}` | Authorized details and audit timeline |
| POST | `/api/requests/{id}/approve` | Approve the current stage |
| POST | `/api/requests/{id}/reject` | Reject with a reason |

Create body example

```json
{"clientRequestId":"9e9231d1-e1da-498f-bca0-dcd364ba7478","applicationId":1,"environment":"NonProduction","accessLevel":"Read","justification":"Review customer records"}
```

Decision bodies contain `version` and, for rejection, `reason`. A new request returns 201, an identical replay returns 200, and reuse with different content returns 409. Validation, missing identity, authorization, missing records and conflicting changes return 400, 401, 403, 404 and 409 respectively.

## Data and architecture

```text
backend/AccessHub.Api/     ASP.NET Core API, workflow, EF model and migrations
backend/AccessHub.Tests/   xUnit HTTP integration tests against PostgreSQL
frontend/app/             Next.js interface, API client and styles
compose.yaml              Local PostgreSQL service
```

The `users` table stores manager references and auditor status. `applications` references owners. `access_requests` references the requester and application and stores the unique client ID, access inputs, status, policy version and concurrency version. `audit_events` references the request and actor and records each transition and rejection reason. The migration creates foreign keys, unique indexes and checks for allowed states and positive versions. EF writes each state change and its audit event in one transaction. A version check in the update prevents two decisions from winning.

## Verification

The test database connection needs permission to create databases. Tests create a uniquely named temporary database, apply migrations, and drop only that database after the test fixture finishes. By default they connect to the Compose PostgreSQL instance. To use another instance, set `ACCESSHUB_TEST_CONNECTION` to a connection string for a role with `CREATEDB` permission.

```powershell
dotnet build AccessHub.sln
dotnet test AccessHub.sln
Set-Location frontend
npm run typecheck
npm run build
```

Tests cover seeded data, standard and high-risk approvals, manager and owner rejection, authorization, input validation, inbox routing, idempotency, concurrent decisions and local CORS. See [REVIEW.md](REVIEW.md) for evidence and limitations.

## Security scope

The identity header is intentionally spoofable for assessment demos. The API resolves it against seeded users and enforces assignments and separation of duties on every protected operation. Do not expose this demo to the internet or use real access data. A deployment needs real authentication, TLS, restricted database credentials and operational controls. The Compose password is for local development only.
