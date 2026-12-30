# AI usage

Codex assisted with the plan, implementation, debugging, tests and documentation. The following are the most consequential interactions observed during this session.

| Ask | Suggestion and decision | Reason |
| --- | --- | --- |
| Design the workflow | Use a numeric EF concurrency token and one `SaveChanges` for state and audit. Accepted. | PostgreSQL arbitrates conflicting writes and rolls back the audit with the state change. |
| Handle duplicate submissions | Add a unique client ID and read the winning row after a unique violation. Accepted. | An application-only existence check cannot prevent simultaneous inserts. |
| Build the test project | Initial EF package references resolved different versions. Changed to an explicit relational reference. | The first test build failed with CS1705 and assembly conflict warnings. |
| Verify the local database | The initial command assumed the runtime included `createdb`. Changed to EF migration database creation. | The executable was absent; migration then succeeded. |
| Configure Next.js | Next inferred the unrelated parent directory as the tracing root. Changed the config to specify the frontend root. | The first build warned about multiple lockfiles. |

## Three things AI got wrong

1. The initial package combination produced incompatible EF assembly references in the test build. The relational package reference now aligns them.
2. The selected PostgreSQL runtime did not contain `createdb`. EF created the database during migration instead.
3. The initial Next configuration allowed automatic root inference to select the home directory. The tracing root is now explicit.

The browser origin approval gate denied local browser access. No alternate browser surface was used to bypass it. HTTP integration tests and production builds provide the available verification evidence.
