# API Design Rules (Nexora)

- **Style:** services use **controller-based Web API** (`[ApiController]`, one controller per resource, attribute routing) — the conventional, reviewer-readable shape. The **Gateway is minimal API** (it's YARP middleware with no endpoints of its own). Decided 2026-07-04.
- **REST-ish, resource-oriented**, JSON. Versioned under the gateway (`/api/...`); clients hit the gateway only.
- **Verbs/status:** GET (safe, cacheable), POST (create/action), PUT/PATCH (update), DELETE. Return 200/201/204; 400 validation, 401 unauth, 403 forbidden (authz), 404, 409 conflict (idempotency/tamper), 422 semantic.
- **Idempotency:** mutating money/enrollment endpoints are idempotent (order id / event id); duplicate → same result, no double effect.
- **Validation:** FluentValidation on every inbound DTO; reject unknown fields; never bind server-owned fields (role, price, educatorId) from the client.
- **Errors:** consistent problem-details shape; never leak stack traces/secrets; correlation id per request. **Implemented** as a shared `GlobalExceptionHandler` in `Nexora.ServiceDefaults` (`AddServiceDefaults` registers it + `AddProblemDetails`; each web app calls `app.UseNexoraExceptionHandler()` first) — unhandled exceptions → generic 500 problem-details + `correlationId`, full detail logged server-side only. Expected errors still return their own `ProblemDetails` (400/401/403/404/409/422) from the controller.
- **Pagination:** cursor or page+size on list endpoints; cap page size.
- **Auth:** Bearer access JWT (validated at gateway + service); refresh via HttpOnly cookie on `/auth` routes only.
- **Contracts:** request/response DTOs are explicit types; event DTOs live in `Nexora.Contracts`. Document endpoints in `docs/API.md`.
