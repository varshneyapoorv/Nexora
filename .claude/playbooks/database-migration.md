# Playbook — EF Migration (per service, db-per-service)

```bash
cd server
dotnet ef migrations add <Name> \
  -p services/<Svc>/Nexora.<Svc>.Infrastructure \
  -s services/<Svc>/Nexora.<Svc>.Api -o Migrations
```

Gotchas this repo has already hit — don't rediscover:
- Every Infrastructure project has a **`DesignTimeDbContextFactory`** (dummy conn string) — `dotnet ef` fails without it because Testing env skips `AddNpgsqlDbContext`.
- **Sqlite parity**: tests run on Sqlite. `DateTimeOffset` ORDER BY needs the provider-guarded `DateTimeOffsetToBinaryConverter` (see any DbContext). Partial-index `HasFilter` SQL must be valid on BOTH providers (`"Status" = 1` is).
- MassTransit outbox tables come from `AddInboxStateEntity()` etc. in `OnModelCreating` — new outbox-using service = those three lines + the migration.
- Migrations apply via `MigrateAsync()` at service startup (skipped under Testing). No manual `database update` needed for local runs.
- **Never** cross-service: a migration touches only its own service's tables (invariant #2).
- Destructive column changes: two-step (add new → backfill → drop old in a later migration) once real data exists (Neon, from alpha).
