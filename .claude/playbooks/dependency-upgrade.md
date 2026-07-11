# Playbook — Dependency Upgrade / Addition

Before adding or bumping anything:
1. **License check** — the lesson that pinned MassTransit: NuGet default-resolved **v9 (commercial)**; v8 is Apache-2.0. Check the license line for every new/bumped package; this project's cost story assumes OSS.
2. **Version pin** — pin explicitly when the latest major is wrong for us (current pins: `MassTransit.* = 8.5.10`). Record the why in decisions-log.
3. **Aspire renames** — Aspire 13 renamed integrations (`Aspire.Hosting.NodeJs`→`Aspire.Hosting.JavaScript`, `AddNpmApp`→`AddViteApp`). If a package "doesn't restore on net10", check for a rename before fighting versions.
4. After bump: full backend suite ×2 + client suite + `npm run build` (tsc catches type breaks) — then a mesh boot smoke if the package touches hosting/transport.
5. Client side: no new external-origin scripts without a decision — the only allowed one is Razorpay Checkout JS (same-site + future CSP assumption).
