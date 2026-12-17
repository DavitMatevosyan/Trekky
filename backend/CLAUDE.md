# Backend

The root CLAUDE.md's rules apply here too. This file adds the commands and the code-level rules for `backend/`.

## Commands

Run them from `backend/`. For a full run, prefer `node tools/verify/run.ts backend` from the repo root (TREK-92).

```bash
dotnet build                               # warnings are errors
dotnet test                                # needs Docker running (Testcontainers starts Postgres)
dotnet test --no-build --filter <Name>     # one test while fixing it
dotnet run --project src/Trekky.Api        # http://localhost:5080, /api/v1/health (or run config "Trekky" in Rider: infra + API + MCP + web)
dotnet run --project src/Trekky.Mcp        # MCP server on http://localhost:5070/mcp, calls the API on :5080 (src/Trekky.Mcp/README.md)
dotnet tool restore && dotnet ef migrations add <Name> --context <Module>DbContext -p src/Modules/<Module>/Trekky.Modules.<Module>.Persistence -s src/Trekky.Api -o Migrations
```

## How the architecture rules look in code

- **Tenancy.** Register a module's DbContext with `AddModuleDbContext<T>(configuration, schema)`. Add the policy in the
  migration with `migrationBuilder.EnableTenantRowLevelSecurity(schema, table)`; never hand-write it.
- **Activity log (ADR-0011).** `modelBuilder.AddOutbox()`, `services.AddModuleOutbox(schema)`,
  `migrationBuilder.EnableOutboxRowLevelSecurity(schema)`, then `db.AddActivityEvent(ActivityEnvelope.Create(...))`
  before the `SaveChanges` that makes the change.
- **A new module:** the `/new-module` skill. Each module is added by the TRK that needs it, as
  `src/Modules/<Name>/Trekky.Modules.<Name>.{Api,Application,Domain,Infrastructure,Persistence}` (ADR-0009).

## C# conventions

- File-scoped namespaces, nullable on, `sealed` by default, records for DTOs, async all the way, no static mutable state.
- Package versions live only in `Directory.Packages.props`. Check for known vulnerabilities before adding or bumping
  one: warnings are errors, so NU190x audit warnings fail the build. Pin a vulnerable transitive package in its
  Security group; never suppress the audit.
