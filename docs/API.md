# Nexora — API surface (as-shipped)

> All client traffic goes through the **gateway** (`/api/...`, `/hubs/...`). `/internal/*`
> is service-to-service only (token-gated, never gateway-routed). Auth = Bearer access
> JWT (in memory on the client); refresh via the HttpOnly cookie on `/api/auth`.
> Errors are RFC-7807 problem-details with a `correlationId`.

## Identity — `/api/auth`
| Method | Route | Auth | Purpose |
|---|---|---|---|
| POST | `/register` | — | Student or Educator (Admin never requestable) |
| POST | `/login` | — | → access token (body) + refresh cookie |
| POST | `/refresh` | cookie | rotate (reuse detection) |
| POST | `/logout` | cookie | revoke refresh family |
| GET | `/me` | Bearer | current user |
| GET | `/admin/educators?status=` · POST `…/{id}/approve|suspend` | Admin | educator lifecycle |
| GET | `/admin/users?search=&role=` | Admin | user list |

## Catalog — `/api/catalog`
| GET | `/courses` · `/courses/featured` · `/courses/search?q=` · `/courses/{slug}` · `/courses/by-id/{id}` | — | public browse/FTS/detail |
| `/educator/**` (courses CRUD, sections, lessons, publish/unpublish) | Educator/Admin | ownership-gated authoring |

## Payments — `/api/payments`
| POST | `/checkout` · `/verify` | Bearer | order+snapshot → verify+split |
| POST | `/webhook` | HMAC (anon) | refund / transfer reconciliation |
| GET | `/orders/me` | Bearer | my orders |
| GET | `/educator/dashboard` | Educator/Admin | own earnings + students |
| GET | `/admin/revenue` | Admin | platform totals |

## Learning — `/api/learning`
| GET | `/enrollments/me` · `/enrollments/me/{courseId}` | Bearer | my library / gate |
| PUT | `/progress` · GET `/progress/{courseId}` | Bearer | resume markers (Redis-buffered) |

## Media — `/api/media`
| POST | `/uploads` · `/uploads/{id}/complete` · GET `/uploads/{id}` | Educator/Admin | presign → validate → status |
| GET | `/stream/lesson/{id}` | anon (preview) / Bearer | grant: YouTube id or HLS + signed cookie |
| GET | `/hls/{courseId}/{lessonId}/{assetId}/**` | signed cookie | private HLS playlists/segments |

## Chat — `/api/chat` + `/hubs/chat`
| GET | `/conversations` · `/conversations/{id}/messages` | Bearer | list / history |
| POST | `/conversations/educator` · `/conversations/{id}/messages` | Bearer | open S↔E / send (rate-limited) |
| POST | `/connections` · `/connections/{id}/accept|reject` · GET `/connections` | Bearer | S↔S requests |
| POST | `/relationships/{userId}/{block|unblock|mute|unmute|archive|unarchive}` | Bearer | flags |
| GET/PUT | `/settings` · `/settings/dnd` | Bearer | educator DND |
| WS | `/hubs/chat` (`?access_token=`) | JWT | SignalR: `SendMessage` → `messageReceived` |

## Conventions
Status: 200/201/204 · 400 validation · 401 unauth · 403 forbidden · 404 (also "not-owned", no oracle) · 409 conflict/idempotency · 413 too-large · 422 semantic · 429 rate-limited. Money endpoints idempotent. FluentValidation on inbound DTOs; server-owned fields never client-bound.
