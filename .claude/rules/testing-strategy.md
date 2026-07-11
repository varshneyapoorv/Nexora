# Testing Strategy (Nexora)

**Philosophy:** a few meaningful tests over exhaustive coverage. Test behavior and boundaries, not implementation details.

**Backend:** xUnit; `WebApplicationFactory` for integration (through the real pipeline); in-memory/testcontainer Postgres where feasible. Priorities (plan.md §12 + PAYMENT_AND_STREAM_HARDENED.md §3):
- Auth: login happy/wrong-password, protected route without token, admin-route-as-student.
- Payment saga: signature valid/tampered, amount≠snapshot→409, price-edited→uses snapshot, split sums, duplicate event/webhook→one enroll+one transfer, transfer-fail→retry+alert.
- Refund: webhook → enrollment removed + group membership removed + cache invalidated.
- Role/ownership: educator can't edit another's course; unapproved can't publish.
- Stream: non-enrolled denied, preview anonymous, Catalog-down→still authorized via projection, unenrolled mid-session→denied ≤60s.

**Frontend:** Vitest + RTL for critical flows (auth, checkout, player gating).

**Rules:** deterministic tests (no real network/clock); one assertion focus per test; run in CI. Never mark a run green if it isn't.
