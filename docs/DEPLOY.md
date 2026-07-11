# Nexora — Deployment (as-shipped, M10)

> Companion to `docs/COST.md` (tiering) and `docs/SECURITY.md` (contract). This is
> the concrete path from the local Aspire mesh to a running deployment, and the
> honest list of what is **code-complete** vs. **environment-only** (needs a cloud
> account / credentials to actually exercise).

## 0. Topology
```
Cloudflare Pages (SPA, static)         Cloudflare R2 + CDN (private HLS)
        │  same registrable domain              ▲ signed-cookie policy (≤60s)
        ▼  app.nexora.example / …/api            │
   ┌─────────────────┐   public ingress ONLY    │
   │  YARP Gateway   │──────────────────────────┘
   └────────┬────────┘   ← security headers, rate limits, size caps, JWT validate
   ═══════ internal ingress only (NOT internet-reachable) ═══════
   Identity · Catalog · Payments · Learning · Media · Chat   +   TranscodeWorker
        │ per-service identity (mTLS / signed service JWT — see §5)
        ▼
   Neon Postgres (db-per-service, via pooler) · CloudAMQP (RabbitMQ) · Redis · R2
```

## 1. Build & publish (Aspire)
Local dev is one command: `dotnet run --project server/Nexora.AppHost` (starts the
mesh + MinIO + the SPA via `AddViteApp`). For deploy, Aspire produces the manifest:
```bash
# Container images + a deployment manifest for the whole mesh
aspire publish server/Nexora.AppHost          # (or: azd up  — Azure Container Apps)
npm --prefix client run build                 # SPA static bundle → Cloudflare Pages
```
Every service is a plain ASP.NET container; the worker is a non-web host. No bespoke
Dockerfiles needed — Aspire/`azd` generate them.

## 2. Managed infrastructure (COST.md §4)
| Component | Managed service | Notes |
|---|---|---|
| Postgres (db-per-service) | **Neon**, one instance, many DBs | **through the pooler — mandatory** (COST.md §5): the free tier's connection cap is hit before real load with 7 services × pools |
| RabbitMQ | **CloudAMQP** ("Little Lemur" free) | connection-capped; fine for our event volume |
| Redis | managed small instance | Learning progress buffer + Chat SignalR backplane |
| Object storage + CDN | **Cloudflare R2 + CDN** | $0 egress; private buckets `nexora-quarantine` + `nexora-media`. **HLS is served origin-proxied through Media at launch** (Media validates the path-scoped signed cookie — the dev path, correctly gated). Edge validation is a **future optimization** (see §9). **Set a 24–48h lifecycle rule on `nexora-quarantine`** — the app deletes raw sources after transcode/reject (review #9), the rule is the backstop for any that slip through. |
| SPA | **Cloudflare Pages** | static; same registrable domain as the API (§4) |

## 3. Compute tiering (COST.md §3 — set per platform)
- **Warm (min-1):** Gateway, Media, Learning, Catalog, **Payments** (retry sweep needs a live instance).
- **Scale-to-zero:** Identity, Transcode (KEDA on the `VideoUploaded` queue; transcode container needs **ffmpeg+ffprobe** in the image + an ephemeral-storage floor ~8–10 GB for a 5 GB input).
- **Always-on:** Chat (persistent WebSockets) + Redis. *Single instance today* — see §5 for what multi-instance needs.

## 4. Same-site domain (locked M5 — no CORS anywhere)
SPA at `/`, API at `/api`, hub at `/hubs/chat`, all on **one registrable domain**. This
is why there is **no CORS** in the codebase and the refresh cookie stays `SameSite=Strict`.
Do not split the SPA and API onto different origins without re-introducing a CORS
allowlist **and** a CSRF redesign (see SECURITY.md A5). The gateway sets a strict CSP on
API responses; the **SPA document CSP is set at the Cloudflare Pages layer** (script/style/img/connect-src for the app's own origin + R2/YouTube).

## 5. Secrets (platform secret store — never committed, S3)
| Key | Where | Purpose |
|---|---|---|
| `Jwt:SigningKeyPem` | Identity | RS256 private key — **required in Production** (fails startup if absent). Rotate: current→`Jwt:PreviousSigningKeyPem`, install new (JWKS serves both) |
| `InternalAuth:Token` | Identity/Catalog/Payments/Learning/Media/Chat | shared `/internal/*` token (interim — see below) |
| `Razorpay:KeyId/KeySecret/WebhookSecret` | Payments | test/live keys; register the webhook URL |
| `Storage:Endpoint/AccessKey/SecretKey` | Media, TranscodeWorker | R2 (dev: MinIO) |
| `Stream:CookieSecret` | Media | HLS signed-cookie HMAC key |
| `Admin:Email/Password` | Identity | seeds the first admin |

**Service-to-service identity (S2) — the one remaining 🟡.** Today `/internal/*` is
gated by a shared `X-Internal-Token` (constant-time, fails closed) + the gateway
hard-denies `/internal/*`. The **target is per-service identity** — either the
platform's **mTLS**/managed-identity between internal services, or short-lived signed
service JWTs (`iss`/`aud`). That is an **ingress/platform concern** (Container Apps
mesh, Cloud Run service identity) and can't be meaningfully exercised in the local
Aspire loop, so it is **implemented as the shared token in code and completed at the
platform layer at deploy** — honestly still 🟡 until the environment is wired.

## 6. Internal-ingress lockdown (S1 — MUST override defaults)
Container Apps / Cloud Run default every service to **public** ingress. Only the
Gateway may have external ingress; **every other service + the worker must be set to
internal-only**. Verify post-deploy: hitting a service URL directly (not via the
gateway) from the internet must fail.

## 7. Pre-deploy checklist
See `.claude/checklists/release.md` — the accumulated gates (signing key fail-closed,
internal token, Razorpay, same-site, tiering, pooler, bucket CORS for browser upload,
ffmpeg image, transcode disk floor, Chat reconciler, tracker→Redis if Chat scales,
MessagePack, CSP/headers, mTLS, request caps).

## 9. HLS delivery at the edge (review #2 — honest scoping)
The signed-cookie design (`courseId|lessonId|assetId|exp` HMAC, ≤60s) is fully implemented
and **enforced at the Media origin**. **Cloudflare R2/CDN has no native signed-cookie
evaluation** (that's a CloudFront feature). So:
- **At launch:** serve HLS **proxied through Media/gateway** — the private bucket stays
  private, Media validates every segment request. Simple and correct; costs a little
  origin bandwidth (video is R2 $0-egress, so this is compute, not egress, cost).
- **Optimization (later):** a **Cloudflare Worker** at the CDN edge that verifies the same
  HMAC (`Stream:CookieSecret` provisioned to the Worker via CF secrets) + path prefix + exp,
  so segments serve from the edge without hitting Media. Until that Worker exists, the CDN
  leg of C2 is **🟡** in SECURITY.md — the control itself (C2) is ✅ at the origin.

## 8. Still environment-only (can't be run without a cloud account / creds)
- Live **Razorpay** test checkout (M5 live-verify) — needs test keys + Route linked account.
- Real **R2 + CDN signed-cookie** playback and browser upload **CORS** (M6/M8) — needs an R2 account.
- Real **ffmpeg transcode** end-to-end (M7) — needs ffmpeg in the image.
- **mTLS / per-service identity** (S2) and **internal-ingress** enforcement (S1) — platform config.
- **CAPTCHA** on register/after-lockout (A1) — deferred, 🔜.
Everything else (auth, authz, payments saga, stream authz, dashboards, chat, the
security headers/caps, the read-model reconciler) is code-complete and test-covered.
