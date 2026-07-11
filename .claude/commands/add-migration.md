---
description: Add an EF Core migration for a Nexora service and update its database.
argument-hint: <ServiceName> <MigrationName>
---

Add an EF Core migration named **$2** to the **$1** service.

Run against that service's `Infrastructure` project (its own DbContext / own DB — never touch another service's DB):

```
dotnet ef migrations add $2 \
  --project server/services/$1/Nexora.$1.Infrastructure \
  --startup-project server/services/$1/Nexora.$1.Api
```

Then review the generated migration for correctness against `plan.md` §7 (this service's entities only), apply it locally with `dotnet ef database update` (same project args), and report the result. If the model change touches money, enrollment, or access control, re-check it against `docs/SECURITY.md` / `docs/PAYMENT_AND_STREAM_HARDENED.md` before applying.
