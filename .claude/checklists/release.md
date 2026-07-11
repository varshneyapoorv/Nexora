# Checklist — Deploy Readiness (compiled from M2/M5 review findings; final gate = M10)

Things that WILL cause incidents if forgotten at deploy. Each traces to a review finding.

- [ ] **`Jwt:SigningKeyPem` provisioned** in the platform secret store — Identity fails startup without it (by design; never auto-generated in Prod). Rotation = move current → `Jwt:PreviousSigningKeyPem`, install new
- [ ] **`InternalAuth:Token`** provisioned to identity/catalog/payments (until M10 per-service identity replaces it)
- [ ] **Razorpay** keys + webhook secret in secret store; webhook URL registered; `CommissionPct` confirmed
- [ ] **Same-site topology**: SPA at `/`, API at `/api` on ONE registrable domain (no CORS exists in the codebase — cross-origin will simply fail, correctly)
- [ ] **Tier placement per COST.md §3**: warm = Gateway/Media/Learning/Catalog/**Payments** (retry sweep needs a live instance); scale-to-zero = Identity/Transcode; always-on = Chat+Redis
- [ ] **Postgres through the pooler** (Neon) — direct connections exhaust the free-tier cap
- [ ] Migrations run per service before traffic (`MigrateAsync` on boot is the current mechanism — fine at this scale)
- [ ] `dotnet dev-certs` artifacts, `keys/`, `*.pem` absent from the artifact
- [ ] **R2 bucket lifecycle rule** to expire orphaned/rejected quarantine objects (M6 qa finding #6 — no in-app cleanup)
- [ ] **Storage bucket CORS**: allow `PUT` from the SPA origin on the quarantine bucket (browser uploads directly to MinIO/R2 — M8 educator upload) — no CORS ⇒ the byte-PUT is blocked
- [ ] **Transcode container: ffmpeg+ffprobe in the image, and an ephemeral-storage floor** (~2–3× max input; a 5 GB upload + renditions is ~8–10 GB transient — M7 qa F2) + scale-to-zero/KEDA on the `VideoUploaded` queue
- [ ] **Chat read-model reconciler** (M9/M2): background sweep vs Learning + staleness bound — currently event-only (reliable but not self-healing)
- [ ] **ConnectionTracker → Redis** if Chat ever runs >1 instance (M3 group eviction is per-instance today)
- [x] ~~Bump/pin `MessagePack`~~ (done M10 — 2.5.302)
- [x] ~~Security headers + CSP, request-size caps~~ (done M10 — gateway headers + 1 MB Kestrel cap)
- [x] ~~Chat read-model reconciler~~ (done M10 — with empty/truncation/zero-educator delete-safety)
- [ ] **Chat reconciler: leader-election/lock** before Chat runs >1 instance (per-instance sweeps otherwise)
- [ ] **Backfill `EnrollmentProjection`/`Enrollment.EducatorId`** for any pre-M10 rows (join to Payments) — post-M10 enrollments carry it
- [ ] M10 deploy-only items outstanding: **per-service identity / mTLS** (S2), **internal-ingress lockdown** (S1), **CAPTCHA** (A1)
