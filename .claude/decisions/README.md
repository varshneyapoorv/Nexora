# decisions/ — ADRs

The running record is **`.claude/memory/decisions-log.md`** (ADR-lite, one line per
decision, newest first, auto-referenced by agents). That stays the source of truth.

This folder is for the rare decision that outgrows a log line: copy
`templates/adr.md` → `ADR-NNN-<slug>.md` here, and link it from the log line.

Numbering starts wherever the first real ADR lands; don't backfill history — the
log already records it.
