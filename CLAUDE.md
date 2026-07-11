# Nexora LMS — Claude Working Context

Production-like, Udemy-inspired LMS. **.NET 10 microservices (.NET Aspire) + React 19 (Vite).**
This file is auto-loaded every session. Keep it lean — it's guardrails + pointers, not the full spec.

## Source of truth (read before non-trivial work)
- **`plan.md`** — the master plan (architecture, services, milestones, decisions). **Authoritative.**
- **`docs/SECURITY.md`** — threat→mitigation contract (codes A/Z/P/C/M/S/I).
- **`docs/PAYMENT_AND_STREAM_HARDENED.md`** — payment saga + stream-authz internals.
- **`docs/COST.md`** — cost model (~₹375–1,430/mo, tiered compute).
- **`Claude/`** — the "backbone" index + reusable prompts (`Claude/README.md`).

When plan.md and this file disagree, **plan.md wins** — and flag the drift.

## Repo layout
```
client/   → React 19 frontend (Vite, TS, TanStack Query, Tailwind, shadcn/ui)
server/   → .NET 10 backend (Nexora.sln — Aspire mesh)
docs/     → SECURITY.md, PAYMENT_AND_STREAM_HARDENED.md, COST.md
Claude/   → Claude backbone (index, reusable prompts) — human-readable, not auto-loaded
.claude/  → functional config (agents, commands, settings) — auto-discovered
plan.md   → master plan
```

## Services (each = own DB, own `Api/Domain/Infrastructure`)
Gateway (YARP) · Identity · Catalog · Payments · Learning · Media · Chat · TranscodeWorker.
Future: `AI` tutor (documented, not built — plan.md §12b).

## Non-negotiable invariants (do not violate without surfacing it)
1. **Gateway is the only public entry point.** Services bind to internal ingress only.
2. **Database-per-service.** A service NEVER reads another service's tables — only via API or events.
3. **Every inbound value is untrusted** (role, ownership, enrollment, price, userId) until re-verified server-side. No authz decision from a client claim.
4. **Payments:** price **snapshotted at order creation**; verify captured amount vs. **snapshot** (never live price); commission from **server config**; events via **transactional outbox**; Route transfer has its **own state machine**.
5. **Stream access:** **path-scoped signed cookies** (≤60s, renewable), never a blanket signed URL; segments in a **private** R2 bucket.
6. **Service-to-service:** **per-service identity** (mTLS / short-lived signed service JWT), never a single shared secret.
7. **Auth:** access JWT in memory (RS256/JWKS); refresh token in HttpOnly+Secure+SameSite=Strict cookie with **reuse detection**.

## Architecture principles (plan.md §4b — intentional restraint)
- **Inside a service:** pragmatic layered ("clean-ish"). **No** MediatR-everywhere, interface-per-class, or use-case objects for trivial CRUD. Over-abstraction is a defect.
- **Between services:** selectively event-driven (MassTransit/RabbitMQ) only where decoupling/retry-safety pays; sync HTTP for reads. **No** event sourcing / choreography-everywhere / full CQRS.
- Build the simplest thing that satisfies the plan. Don't add features, abstractions, or error handling for scenarios that can't happen.

## Conventions
- Backend projects: `Nexora.<Thing>` (e.g. `Nexora.Catalog.Api`, `Nexora.Contracts`, `Nexora.AppHost`).
- Event/message DTOs live in `Nexora.Contracts` (shared) so producers/consumers can't drift.
- EF Core + Npgsql, PostgreSQL (local now → Neon at alpha); connection strings via config, **through a pooler**.
- Frontend: feature folders under `client/src/features/*`; TanStack Query for server state; Tailwind + shadcn/ui.
- Secrets via env / user-secrets / platform store — **never committed**.

## Commands (fill in as scaffolding lands)
- Backend run (Aspire): `dotnet run --project server/Nexora.AppHost`  *(after M1)*
- Backend test: `dotnet test server/Nexora.sln`
- Frontend dev: `npm --prefix client run dev`
- Frontend test: `npm --prefix client test`

## How to work here
- Follow the **milestone order** in plan.md §11. **M1 ✅ M2 ✅ M3 ✅ M4 ✅ M5 🟡 (Razorpay creds) M6 🟡 (R2/ffmpeg) M7 🟡 (built + 70/70; ffmpeg pending) M8 🟢 M9 🟢 M10 🟢 (hardening: headers/CSP, 1 MB request cap, Chat read-model reconciler, RS256 pin; deploy documented — docs/DEPLOY.md) — **ALL 10 MILESTONES BUILT**. Remaining = environment-only: Razorpay/R2/ffmpeg live verifies, per-service identity/mTLS + internal-ingress at deploy (S1/S2), CAPTCHA (A1).**
- **Consolidated review done (2026-07-07):** `docs/REVIEW-M1-M10.md` — no CRITICAL/HIGH exploitable hole; **all 20 findings fixed** (transcode transient-retry vs input-fail, HLS origin-proxy honesty, ffprobe concurrency cap, Chat reconnect/rejection/pairing races, suspended-educator checkout block, admin SQL-aggregation + paging, gateway payments-admin/hub limiters). **Tests now 90/90 backend + 12/12 client.**
- **Infra rule (learned in M3):** any service that validates JWTs must get `.WithReference(identity)` in `Nexora.AppHost` — otherwise it can't discover Identity's JWKS and 401s every token.
- Before payment/stream/auth work, re-read the relevant hardened doc — those are binding.
- Match surrounding code's style; keep diffs focused; report test results honestly.

## Imported rules & memory (kept lean — detail lives in plan.md/docs)
@.claude/rules/coding-standards.md
@.claude/rules/security-guidelines.md
@.claude/rules/api-design-rules.md
@.claude/rules/testing-strategy.md
@.claude/rules/repo-conventions.md
@.claude/memory/project-context.md
@.claude/memory/glossary.md

> Not imported (read on demand, referenced by agents/commands): `.claude/memory/system-architecture.md`, `.claude/memory/decisions-log.md`.
> `.claude/` also holds: `agents/` (subagents), `commands/` (slash commands), `skills/` (payment-saga, stream-authz), `checklists/` (milestone-done, security-review, release), `playbooks/` (incidents, bug-fix, migrations, deps), `templates/`, `onboarding/`, `hooks/`, `logs/`. `context/` + `decisions/` are mapping READMEs, not content. Index: `Claude/README.md`.
