---
description: Scaffold a new Nexora backend microservice in the layered pattern and wire it into the Aspire mesh.
argument-hint: <ServiceName>  (e.g. Catalog, Payments)
---

Scaffold the **$1** microservice for the Nexora LMS backend.

Use the `dotnet-service-scaffolder` subagent. Follow `plan.md` §3 (this service's ownership + responsibility), §6 (project layout), and §7 (its data-model slice). Enforce the invariants in `CLAUDE.md` — own DB, no cross-service table access, pragmatic layered (no MediatR/over-abstraction), events via `Nexora.Contracts`, wired into `Nexora.AppHost` + `Nexora.ServiceDefaults`.

Steps: create `Nexora.$1.Api/Domain/Infrastructure`, add to `Nexora.sln`, add EF Core DbContext + entities, register in AppHost (Postgres, RabbitMQ if it uses events), then `dotnet build` and report the result. Keep the diff minimal and consistent with any existing service.
