# Chat Rework — Roadmap

**Spec:** [`docs/superpowers/specs/2026-12-09-chat-rework-design.md`](../specs/2026-12-09-chat-rework-design.md)

The spec spans six independently shippable phases. Each phase gets its own implementation plan, one PR into `development`, and must leave staging green. Production receives everything in a single `development → main` release after Phase 5.

| Phase | Plan | Status | Depends on |
|---|---|---|---|
| 0 — Design-system foundation (tokens, `Surface`, `lint:design`) | [2026-12-09-phase-0-design-foundation.md](2026-12-09-phase-0-design-foundation.md) | Ready | — |
| 1 — ChatService backend + infra | [2026-12-09-phase-1-chat-service.md](2026-12-09-phase-1-chat-service.md) | Ready | — |
| 2 — Webapp chat UI | to be written after Phase 1 merges | Not started | 0, 1 |
| 3 — Chat statistics (StatsService + profile/admin/sidebar UI) | [2026-12-09-phase-3-chat-stats.md](2026-12-09-phase-3-chat-stats.md) | Ready | 1 (events), 0 (UI) |
| 4 — Q&A removal + `/questions` redirect + infra cleanup | to be written after Phase 2 merges | Not started | 2, 3 |
| 5 — Design audit of every page + STYLE.md | to be written after Phase 4 merges | Not started | 0, 4 |

**Why later plans are deferred:** Phases 2–5 consume the concrete API shapes, file names and component names that Phases 0–1 create. Writing them now would bake in guesses that the earlier phases may change. Phase 0 and Phase 1 have no dependency on each other and can run in parallel (separate worktrees, separate PRs).

## Execution model (mandatory)

This branch (`docs/chat-rework-plan`) holds planning only. Implementation is done by a **separate orchestrator agent** using **superpowers:subagent-driven-development**: one fresh implementer subagent per task, then spec-compliance review and code-quality review before the next task.

**Model budget:** the orchestrator and every subagent run on **Sonnet at most**. Never use Opus. Use **Haiku** wherever the task is mechanical:

| Work | Model |
|---|---|
| Copy-paste-from-plan tasks with full code given (contracts, DTOs, options, config/JSON, Dockerfile, k8s/terraform/CI edits, docs, the Phase 0 border burn-down) | Haiku |
| Running builds/tests and reporting output | Haiku |
| Tasks with non-trivial logic or likely API drift (Wolverine outbox, `GenerationRunner`, send/regenerate handlers, Redis Lua scripts, SSE helper, linter engine) | Sonnet |
| Reviews (spec compliance + code quality) | Sonnet |
| Orchestrator | Sonnet |

If a Haiku implementer fails a task twice (failing tests or a failed review), re-dispatch that task on Sonnet.

**Workspace:** each phase runs in its own git worktree, on a branch cut from `development` (for example `feature/chat-phase-0-design-foundation`, `feature/chat-phase-1-chat-service`), and lands as its own PR into `development`. Phases 0 and 1 can run in parallel. Merge this docs branch into `development` first, or cherry-pick its commits into each phase branch, so the plans are present.

**Conventions for every phase**
- Branch off `development`; PR back into `development`.
- Package versions only in `Directory.Packages.props`.
- No hex colours in the webapp; semantic tokens only.
- Commit messages without AI attribution trailers.
- Before claiming a task done: run the build and the relevant tests and paste the real output. Explicitly flag Docker-gated tests that were skipped.
