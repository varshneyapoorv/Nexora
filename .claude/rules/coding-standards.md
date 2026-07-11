# Coding Standards (Nexora)

**Backend (.NET 10 / C#)**
- Nullable enabled; `async`/`await` end-to-end (no `.Result`/`.Wait()`); `CancellationToken` on I/O.
- Names: `Nexora.<Service>.{Api,Domain,Infrastructure}`; PascalCase types/methods, camelCase locals.
- EF Core: no raw string SQL; explicit configs; migrations per service.
- Prefer records for DTOs/events; keep domain logic in Domain, I/O in Infrastructure.
- No premature abstraction — see repo-conventions. Small methods, guard clauses, early returns.

**Frontend (React 19 / TS)**
- Function components + hooks; no `any` for server data; server state via TanStack Query.
- Tailwind classes over ad-hoc CSS; shadcn/ui components before custom.
- One typed API client; feature-scoped hooks.

**Both**
- Format before commit (`dotnet format`, Prettier/ESLint). Meaningful names > comments; comment *why*, not *what*.
- Don't add error handling for impossible states; validate only at boundaries.
