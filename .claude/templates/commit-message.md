# Commit message convention (Conventional Commits)

```
<type>(<scope>): <imperative summary, <=72 chars>

<body: what & why, not how — wrap ~72 cols>

<footer: BREAKING CHANGE / refs>
```

**Types:** feat, fix, refactor, perf, test, docs, chore, build, ci.
**Scope:** service/feature — e.g. `payments`, `catalog`, `client/checkout`, `apphost`.

**Examples**
- `feat(payments): split capture via Razorpay Route + earnings ledger`
- `fix(media): scope signed cookie to lesson path, not whole course`
- `test(learning): idempotent enrollment on duplicate PaymentVerified`

Rules: imperative mood ("add", not "added"); one logical change per commit; reference the milestone/issue in the footer. Commit only when asked.
