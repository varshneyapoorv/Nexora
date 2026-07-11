# Onboarding — Developer Quick Start

## Prereqs
.NET 10 SDK · Node 22+ · Docker Desktop (running) · VS 2026 or VS Code

## Run everything (one command)
```bash
npm --prefix client install          # first time only
dotnet run --project server/Nexora.AppHost
```
- App: http://localhost:5173 (SPA; Vite proxies `/api` → gateway)
- Aspire dashboard: https://localhost:17100 (logs/traces per service)
- Gateway direct: http://localhost:5178
- First run pulls Postgres/RabbitMQ/Redis containers and seeds 3 courses.
- Stop: Ctrl+C in the console; lingering containers: `docker stop $(docker ps -q)` (volumes persist).

## Test
```bash
dotnet test server/Nexora.sln        # backend (xUnit, Sqlite in-memory, Test auth scheme)
npm --prefix client test             # frontend (Vitest)
```

## Read in this order
1. `CLAUDE.md` — invariants (memorize the 7)
2. `plan.md` §11 — where we are (milestone status in CLAUDE.md)
3. `server/m<N>.md` — per-milestone runbook incl. recorded verification + gotchas
4. Before touching auth/payments/stream: `docs/SECURITY.md` + `docs/PAYMENT_AND_STREAM_HARDENED.md` (binding)

## Conventions that bite newcomers
- Services are **controller** Web APIs; the gateway is minimal-API YARP. Routes are `/api/<service>/...`.
- A service NEVER reads another service's DB — events (`Nexora.Contracts`) or `/internal/*` HTTP.
- Any JWT-validating service needs `.WithReference(identity)` in AppHost or every token 401s.
- Tests authenticate via `X-Test-Sub`/`X-Test-Role` headers (Test scheme), not real JWTs.
- Secrets via `dotnet user-secrets` — never in appsettings. Admin seed + Razorpay keys live there.
- Commit/push only when asked; conventional messages (`templates/commit-message.md`).
