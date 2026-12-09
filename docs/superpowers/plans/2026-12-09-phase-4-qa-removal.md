# Phase 4 — Q&A Removal, `/questions` Redirect, Infra Cleanup Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Delete everything that belonged to the Stack Overflow–style Q&A (QuestionService, VoteService, SearchService/Typesense, DataSeederService, reputation, tags, Q&A stats, Q&A webapp pages), redirect `/questions*` to `/chat` with a real 301, clean k8s/terraform/CI/docs, and rewrite `CLAUDE.md` for the chat architecture — while leaving build and tests green after every task and leaving every irreversible production action to an operator.

**Architecture:** Consumers are deleted before providers. Webapp goes first (add redirect → unlink → delete pages → delete actions/types), then backend contract consumers (ProfileService reputation, StatsService Q&A projections), then deployment wiring (AppHost, k8s, CI, terraform), then whole projects, then the shared `Overflow.Contracts` / `Overflow.Common` leftovers, then docs. Databases, RabbitMQ queues, Typesense collection, Infisical secrets and live k8s objects are **never** touched by a task — they are in the "Operator follow-up" section.

**Tech Stack:** .NET 11 / EF Core / Marten / Wolverine / CommandFlow, Next.js 16 (App Router, `next.config.ts` redirects, `proxy.ts`), Vitest, Kustomize, Terraform, GitHub Actions.

**Spec:** `docs/superpowers/specs/2026-12-09-chat-rework-design.md` (D1, D4, D8, D9; §2 Removed/Changed; §7 Phase 4 + production cutover; §8; §9). **Roadmap:** `docs/superpowers/plans/2026-12-09-chat-rework-roadmap.md` (execution model and model budget).

**Workspace:** git worktree `/Users/vmelnichenko/personal/overflow-phase4`, branch `feature/chat-phase-4-qa-removal` (Phases 0+1+2+3 merged). Never touch `/Users/vmelnichenko/personal/overflow` or `../overflow-phase0..3`.

**Execution model (mandatory, from the roadmap):** orchestrator and every subagent run on **Sonnet at most; never Opus**. Each task below states its model (Haiku for mechanical work with explicit file lists, Sonnet for judgement/API-drift work). If a Haiku implementer fails a task twice (failing build/tests or failed review), re-dispatch it on Sonnet. After each task: spec-compliance review + code-quality review (Sonnet) before the next task. Commit messages carry **no AI attribution trailers**. Never commit `.env` files. Do not edit `webapp/.env.development`. Package versions only in `Directory.Packages.props`.

**Access blockers (stated up front, per global instructions):** this plan needs only the local repo, `dotnet`, `node`/`npm`, `kubectl` (offline `kubectl kustomize` render only), `terraform` (offline `fmt`/`validate` only), `docker` (Testcontainers-gated tests). No Jira/Confluence/Nexus/Azure/cluster access is needed or used. Not reachable and therefore **not verified by this plan**: the live cluster, RabbitMQ, Postgres, Typesense, Infisical, GitHub Actions secrets. Two files were unreadable during planning because of tool deny rules and are described from grep output only: `k8s/base/infisical/secret.yaml` (not edited by any task) and `webapp/src/lib/auth/credentials-provider.ts` (Task 6 says exactly which line to remove; the implementer must open it).

---

## Baseline (verified while writing this plan)

Worktree HEAD = Phases 0–3 merged. Observed, not assumed:

| Check | Result |
|---|---|
| `dotnet build Overflow.slnx` | `Build succeeded. 0 Warning(s) 0 Error(s)` |
| `dotnet test Overflow.slnx --no-build` | UnitTests 25/25, StatsService.Tests 60/60, ChatService.Tests 76/76, 0 skipped (Docker was up) |
| `cd webapp && npm test` | 15 files, 117 tests passed |
| `cd webapp && npx tsc --noEmit` | no output (clean) |
| `cd webapp && npm run lint:design` | `design-system lint passed` |

No problems found in the merge of Phases 2 and 3.

---

## Decisions and spec ambiguities resolved

| # | Question | Resolution | Why |
|---|---|---|---|
| A1 | Is SearchService / Typesense removed? | **Yes**, whole project, AppHost container, `TypesenseOptions` config, `Typesense` NuGet, `TypesenseHealthCheck`, terraform `typesense_*` variable, CI `TF_VAR_typesense_*` env. | Spec D1/D4/§2: search over topics is Postgres FTS inside ChatService. The shared Typesense *server* lives in the separate `infrastructure-helios` repo and is not touched. |
| A2 | Reputation: "ProfileService: reputation field" | Remove the `UserProfile.Reputation` column (EF migration `RemoveReputation`), from `ProfileDto`/`ProfileSummaryDto`, the `sortBy=reputation` branch (list now ordered by display name), admin users ordering (now by display name), and webapp `Profile.reputation`, session `user.reputation`, admin Reputation column. The migration auto-runs at startup and drops a column of data the spec already writes off (D8). | Spec §2 Removed. |
| A3 | `/questions*` redirect status | Use `statusCode: 301` in `next.config.ts` `redirects()`. Do **not** use `permanent: true` (Next emits 308). | Spec D9 literally says 301. Config redirects run before `proxy.ts`, so unauthenticated users hit `/chat` and are then sent to `/auth-gate` by the existing rule. |
| A4 | `lib/profiles.ts` `fetchProfileMap` | **Delete** (its only callers are `question-actions.ts` and `getTopUsers`, both removed). | Spec §2: "if it has no remaining callers". Verified by grep in Task 5. |
| A5 | `components/rte/` (TipTap editor) | **Delete** with `@tiptap/*` dependencies. Only `QuestionForm.tsx` and `AnswerForm.tsx` use it; chat uses a plain `Composer` textarea. | Nothing else consumes it (grep in Task 3). `@tailwindcss/typography` stays: chat `MarkdownContent` uses `prose`. |
| A6 | `HtmlSanitizer` hard rule in CLAUDE.md | Replace with a markdown rule: chat content is markdown rendered via `react-markdown` **without** `rehype-raw`, never `dangerouslySetInnerHTML`. Remove the `HtmlSanitizer` NuGet from `Directory.Packages.props` (only QuestionService used it). Add "if user HTML is ever reintroduced it must be sanitized server-side". | Spec §3.1 requires the markdown statement "alongside the rule". |
| A7 | NotificationService "answer/question templates, if any" | There are **none** (templates: PasswordReset, Welcome, VerifyEmail; no Q&A event handlers). The service stays untouched except the **Welcome** email copy, which says "ready to ask questions, share answers" — reworded. | Verified by grep. |
| A8 | Right sidebar visibility rule (Phase 3 note) | New pure function `showRightSidebar(pathname)` in `webapp/src/lib/layout.ts`: shown only on `/profiles/*` (hosts "Popular models this week" + support button). Chat has none (spec §5.1), poker rooms none, admin none. Unit-tested. The old rule (`/questions`, `/tags`, `/profiles` exact) matched no surviving page except a `/profiles` list page that does not exist. | Decision for the user: alternatives are "also on `/`" or "delete the sidebar"; Phase 5's visual pass can revisit. |
| A9 | "Drop DBs and Marten Q&A streams" (spec §7 Phase 4) | **Not automated.** Operator follow-up section with exact SQL/commands, backup-first. Code stops using `questionDb`, `voteDb`, Marten `QuestionCreated`/`UserReputationChanged`; leftover data is inert. | Conservative per instructions: destructive/prod-affecting. |
| A10 | Production cutover `kubectl delete` of removed workloads (spec §7) | Operator follow-up. `kubectl apply -k` does not prune, so the removed Deployments/Services/Ingresses keep running until deleted. | Spec §7 + instructions. |
| A11 | RabbitMQ leftovers | Wolverine conventional routing names listener queues `{MessageFullName}.{ApplicationName}` (see `WolverineExtensions.cs`). Queues of removed services (including **`Overflow.Contracts.UserDeleted.Overflow.QuestionService` / `...VoteService`, which are still bound to the `UserDeleted` exchange and will grow forever**) must be deleted by the operator right after deploy. Listed explicitly below. | Real risk found by reading the code. |
| A12 | Keycloak `ai-assistant@overflow.local` seed user, `AI_ANSWER_*` Infisical secrets, the live AI user profile row | Left in place (inert). Realm JSON user stays; only doc wording changes. Operator may delete later. | Not Q&A code; deleting users is irreversible. |
| A13 | `AdminUserUpdated` contract | Untouched (already unused, not Q&A). Out of scope. | YAGNI. |
| A14 | STYLE.md | Phase 4 only removes references to deleted components. The light-theme ladder rewrite and `Surface` guidance are Phase 5 (spec §6e). | Spec §7 phase split. |
| A15 | k8s reset scripts (`k8s/scripts/reset-*.sh/.ps1`) | Edited as text only (database list, service list, Typesense steps removed, `chats` DB added). They are operator tools; nothing runs them. | They currently list `*_questions`, `*_votes` and never listed `*_chats`. |
| A16 | `/admin/tags` bookmark | Not redirected (404). Admin-only route, no external links. | YAGNI. |

---

## Removal inventory (every item verified against the real tree)

### Backend / repo-level

| Item | Path(s) | Action | Task |
|---|---|---|---|
| Whole projects | `Overflow.QuestionService/`, `Overflow.VoteService/`, `Overflow.SearchService/`, `Overflow.DataSeederService/` (incl. Dockerfiles, migrations, READMEs) | `git rm -r` | 12, 13 |
| Solution entries | `Overflow.slnx` (4 `<Project>` lines) | remove | 12, 13 |
| Unit tests tied to DataSeeder | `tests/Overflow.UnitTests/AnswerHtmlRendererTests.cs`, `LlmJsonTests.cs`, `ProjectReference` to DataSeederService in `Overflow.UnitTests.csproj` | delete / edit | 12 |
| ProfileService reputation | `Models/UserProfile.cs`, `DTOs/ProfileDto.cs`, `DTOs/ProfileSummaryDto.cs`, `Features/Profiles/Queries/ProfileQueries.cs`, `Features/Profiles/Queries/GetAdminUsers.cs`, `Features/Profiles/Commands/AdminUpdateUser.cs`, `Controllers/ProfilesController.cs`, `MessageHandlers/UserReputationChangedHandler.cs`, new EF migration | edit / delete / add | 9 |
| EstimationService client DTO | `Overflow.EstimationService/Clients/ProfileServiceClient.cs:95` (`int Reputation`) | edit | 9 |
| StatsService Q&A | `Controllers/StatsController.cs`, `Features/Stats/Queries/StatsQueries.cs`, `MessageHandlers/QuestionCreatedHandler.cs`, `MessageHandlers/UserReputationChangeHandler.cs`, `Projections/TrendingTagsProjection.cs`, `Projections/TopUsersProjection.cs`, `Models/TagDailyUsage.cs`, `Models/UserDailyReputation.cs`; edits to `Program.cs`, `MessageHandlers/UserDeletedHandler.cs`, `tests/Overflow.StatsService.Tests/Integration/UserDeletedHandlerTests.cs` | delete / edit | 10 |
| Contracts | `QuestionCreated`, `QuestionUpdated`, `QuestionDeleted`, `AnswerAccepted`, `AnswerCountUpdated`, `VoteCasted`, `VoteTargetType`, `UserReputationChanged`, `ReputationReason`, `Helpers/ReputationHelper` (+ README) | delete / edit | 14 |
| Common | `Health/TypesenseHealthCheck.cs`, `AddTypesenseHealthCheck` in `CommonExtensions/HealthCheckExtensions.cs`, `Typesense` PackageReference in `Overflow.Common.csproj`, the Typesense key constant in `ConfigurationKeys.cs`, Q&A members of `CacheConstants.cs`, stale comment in `WolverineExtensions.cs` | edit / delete | 14 |
| Packages | `Directory.Packages.props`: `HtmlSanitizer`, `Typesense`, `Refit`, `Refit.HttpClientFactory` (+ any other package with zero remaining `PackageReference`) | remove if unreferenced | 14 |
| AppHost | `Overflow.AppHost/AppHost.cs` (Typesense container + key, `questionDb`, `voteDb`, question/search/vote services, data seeder, 4 YARP routes), `appsettings.Development.json` (`TypesenseOptions` block), `README.md` | edit | 11, 21 |
| Notification copy | `Overflow.NotificationService/Templates/Html/Welcome.html`, `Text/Welcome.txt` | reword | 15 |
| k8s | `k8s/base/{question-svc,search-svc,vote-svc,data-seeder-svc}/`, overlays `staging|production/kustomization.yaml` (resources, images, replicas), `ingress.yaml` (4 Ingress docs each), stale comments in `k8s/base/{profile,stats}-svc/*`, `k8s/README.md`, `k8s/scripts/reset-{staging,production}.{sh,ps1}` | delete / edit | 16, 17, 22 |
| CI | `.github/workflows/ci-cd.yml` (image matrix ×4, the Typesense `TF_VAR_*` line, rollout ×3 ×2 envs, log dumps, smoke tests), `.github/dependabot.yml` docker dirs | edit | 18 |
| Terraform | `terraform/data.tf` (`question`/`vote` DB names, typesense locals), `main.tf` (comments, `QUESTION_DB`, `VOTE_DB`, Typesense keys ×2), `outputs.tf`, `variables.tf` (Typesense variable), `terraform.tfvars.example`, `README.md` | edit | 19, 22 |
| Docs | `CLAUDE.md` (rewrite), `README.md`, `Overflow.{AppHost,Common,Contracts,ProfileService,StatsService}/README.md`, `docs/{INFISICAL_SETUP,INFRASTRUCTURE,NETWORK_ARCHITECTURE,QUICKSTART,KEYCLOAK_SETUP,PENDING_MAJOR_UPGRADES}.md`, `docs/postman/overflow-api.postman_collection.json`, `docs/keycloak/*.json` (description text only) | edit | 14, 20, 21, 22 |

### Webapp (`webapp/`)

| Item | Path(s) | Action | Task |
|---|---|---|---|
| Redirect | `next.config.ts` + `src/lib/legacy-redirects.test.ts` | add 301 | 1 |
| Nav / layout / copy | `src/components/SideMenu.tsx`, `RightSidebar.tsx`, new `src/lib/layout.ts` + test, `src/app/(main)/admin/layout.tsx`, `admin/AdminNav.tsx`, `src/proxy.ts`, `src/app/(main)/auth-gate/page.tsx`, `src/app/(auth)/signup/page.tsx`, `src/app/(main)/admin/users/UsersTable.tsx` (copy), `src/lib/actions/profile-actions.ts` (`revalidatePath('/questions')`) | edit | 2 |
| Q&A routes + exclusive consumers | `src/app/(main)/questions/**` (22 files), `src/components/nav/SearchInput.tsx`, `src/components/AuthorBadge.tsx`, `src/components/rte/**`, `src/lib/actions/question-actions.ts`, `src/lib/hooks/useAnswerStore.ts`, `src/lib/schemas/{questionSchema,answerSchema}.ts` | delete | 3 |
| Tags | `src/app/(main)/admin/tags/**`, `src/lib/actions/tag-actions.ts`, `src/lib/hooks/useTagStore.ts`, `src/lib/schemas/tagSchema.ts`, `src/components/TrendingTags.tsx`; edit `src/components/Providers.tsx` | delete / edit | 4 |
| Top users + profile map | `src/components/TopUsers.tsx`, `getTopUsers` + `getUserProfiles` in `profile-actions.ts`, `src/lib/profiles.ts` | delete | 5 |
| Types + reputation | `src/lib/types/index.ts` (`Question`, `QuestionParams`, `Answer`, `Tag`, `TrendingTag`, `VoteRecord`, `Vote`, `TopUser`, `TopUserWithProfile`, `Profile.reputation`), `src/lib/types/next-auth.d.ts`, `src/lib/auth/jwt-callback.ts`, `src/lib/auth/credentials-provider.ts`, `src/lib/auth/token-utils.ts` (comment), `admin/users/UsersTable.tsx` + `UserRow.tsx` (Reputation column) | edit | 6 |
| HTML helpers, deps, lint list, icons | `src/lib/html.ts`, `src/lib/util.ts` re-export line, `package.json`/`package-lock.json` (`@tiptap/*` x4), `scripts/lint-design.mjs` (`LEGACY_QA_PATHS`, `isIgnoredPath`) + its test, unused animated icons (`Flame`, `Trophy`, `TrendingUp`, `Tag`, `GraduationCap`) | delete / edit | 7 |
| Style docs | `webapp/STYLE.md` (stale component names only) | edit | 8 |

### Kept on purpose

`Overflow.NotificationService` (password reset / verify email / welcome), `Overflow.EstimationService`, `Overflow.ChatService`, `Overflow.StatsService` (chat part), `Overflow.ProfileService` (minus reputation), `components/AppPagination.tsx` (admin users), `PopularModels.tsx`, `@tailwindcss/typography`, home page `/` (planning-poker landing), guest-account flow, `AdminUserUpdated`, Keycloak realm JSONs.

---

## Task list (model per task)

| # | Task | Model |
|---|---|---|
| 0 | Baseline check in the worktree | Haiku |
| 1 | `/questions*` -> `/chat` 301 redirect with test | Haiku |
| 2 | Webapp: unlink Q&A (nav, sidebar rule, admin, proxy, copy) | Haiku |
| 3 | Webapp: delete Q&A routes and exclusive consumers | Haiku |
| 4 | Webapp: delete tags | Haiku |
| 5 | Webapp: delete top users, profile map, dead actions | Haiku |
| 6 | Webapp: types cleanup and reputation removal | Haiku |
| 7 | Webapp: html helpers, TipTap deps, lint legacy list, unused icons | Haiku |
| 8 | STYLE.md stale references | Haiku |
| 9 | ProfileService + EstimationService: remove reputation (migration) | **Sonnet** |
| 10 | StatsService: remove Q&A projections/handlers/endpoints | Haiku |
| 11 | AppHost: remove Typesense, Q&A services, DBs, routes | Haiku |
| 12 | Delete DataSeederService + dependent unit tests | Haiku |
| 13 | Delete VoteService, QuestionService, SearchService | Haiku |
| 14 | Contracts, Common, NuGet package leftovers | Haiku |
| 15 | NotificationService Welcome copy | Haiku |
| 16 | k8s base + overlays + ingress | Haiku |
| 17 | k8s reset scripts | **Sonnet** |
| 18 | CI workflow + Dependabot | Haiku |
| 19 | Terraform | Haiku |
| 20 | CLAUDE.md rewrite | Haiku |
| 21 | README + service READMEs | Haiku |
| 22 | `docs/` + k8s/terraform READMEs + postman | Haiku |
| 23 | Full verification + leftover grep | Haiku |
| 24 | Final review of the whole branch | **Sonnet** |

---

## Part A — Webapp

### Task 0: Baseline (Haiku)

**Files:** none.

- [ ] **Step 1: Confirm worktree and branch**

Run: `cd /Users/vmelnichenko/personal/overflow-phase4 && git status -sb | head -3`
Expected: first line `## feature/chat-phase-4-qa-removal`; no modified files.

- [ ] **Step 2: Run the baseline**

Run: `dotnet build Overflow.slnx 2>&1 | tail -4` -> `Build succeeded.` and `0 Error(s)`.
Run: `dotnet test Overflow.slnx --no-build 2>&1 | grep -E "Passed!|Failed!"` -> three `Passed!` lines (25, 60, 76 tests). Docker must be running; if Testcontainers tests are skipped, report that as an environment blocker.
Run: `cd webapp && npm test 2>&1 | tail -6 && npx tsc --noEmit && npm run lint:design 2>&1 | tail -2` -> 15 files / 117 tests passed, no tsc output, `design-system lint passed`.

No commit.

---

### Task 1: `/questions*` -> `/chat` 301 redirect (Haiku)

**Files:**
- Modify: `webapp/next.config.ts`
- Create: `webapp/src/lib/legacy-redirects.test.ts`

- [ ] **Step 1: Write the failing test**

Create `webapp/src/lib/legacy-redirects.test.ts`:

```ts
import {describe, expect, it} from "vitest";
import nextConfig from "../../next.config";

describe("legacy Q&A redirects (spec D9)", () => {
    it("301-redirects /questions and everything below it to /chat", async () => {
        const rules = await nextConfig.redirects?.();
        expect(rules).toEqual([
            {source: "/questions/:path*", destination: "/chat", statusCode: 301},
        ]);
    });

    it("uses statusCode 301, not permanent:true (which Next serves as 308)", async () => {
        const rules = (await nextConfig.redirects?.()) ?? [];
        for (const rule of rules) {
            expect("permanent" in rule).toBe(false);
            expect("statusCode" in rule && rule.statusCode).toBe(301);
        }
    });
});
```

- [ ] **Step 2: Run it to verify it fails**

Run: `cd webapp && npx vitest run src/lib/legacy-redirects.test.ts`
Expected: FAIL (`nextConfig.redirects` is undefined, `expected undefined to deeply equal [...]`).

- [ ] **Step 3: Implement**

In `webapp/next.config.ts`, add this property inside the `nextConfig` object, directly after `output: 'standalone',`:

```ts
    // Spec D9: the Q&A is gone; old links land on the chat. `/questions/:path*` also matches `/questions`.
    // statusCode (not `permanent: true`) because Next serves `permanent` as 308 and the spec says 301.
    async redirects() {
        return [
            {source: '/questions/:path*', destination: '/chat', statusCode: 301},
        ];
    },
```

- [ ] **Step 4: Run the test and the type check**

Run: `cd webapp && npx vitest run src/lib/legacy-redirects.test.ts` -> 2 passed.
Run: `cd webapp && npx tsc --noEmit` -> no output.

- [ ] **Step 5: Check the real HTTP behaviour**

```bash
cd /Users/vmelnichenko/personal/overflow-phase4/webapp
npx dotenv -e .env.development -- next dev -p 3999 --hostname 127.0.0.1 > /tmp/phase4-dev.log 2>&1 &
DEV_PID=$!
sleep 15
curl -s -o /dev/null -D - "http://127.0.0.1:3999/questions/abc?tag=x" | head -5
kill $DEV_PID
```
Expected: `HTTP/1.1 301 Moved Permanently` and a `location:` header starting with `/chat`. If port 3999 is busy pick another. If the dev server cannot start for an environment reason, report it as a blocker (the unit test still covers the rule).

- [ ] **Step 6: Commit**

```bash
git add webapp/next.config.ts webapp/src/lib/legacy-redirects.test.ts
git commit -m "feat(webapp): 301-redirect /questions to /chat"
```

---

### Task 2: Webapp — unlink Q&A (Haiku)

After this task nothing links to `/questions`, the right sidebar no longer renders TrendingTags/TopUsers, and the old pages are still on disk (deleted in Task 3), so everything still compiles.

**Files:**
- Create: `webapp/src/lib/layout.ts`, `webapp/src/lib/layout.test.ts`
- Modify: `webapp/src/components/SideMenu.tsx`, `webapp/src/components/RightSidebar.tsx`, `webapp/src/app/(main)/admin/layout.tsx`, `webapp/src/app/(main)/admin/AdminNav.tsx`, `webapp/src/proxy.ts`, `webapp/src/app/(main)/auth-gate/page.tsx`, `webapp/src/app/(auth)/signup/page.tsx`, `webapp/src/app/(main)/admin/users/UsersTable.tsx`, `webapp/src/lib/actions/profile-actions.ts`

- [ ] **Step 1: Failing test for the sidebar rule**

Create `webapp/src/lib/layout.test.ts`:

```ts
import {describe, expect, it} from "vitest";
import {showRightSidebar} from "@/lib/layout";

describe("showRightSidebar", () => {
    it("shows on profile pages", () => {
        expect(showRightSidebar("/profiles/abc-123")).toBe(true);
        expect(showRightSidebar("/profiles")).toBe(true);
    });

    it("hides on chat, poker, admin, home and legacy Q&A paths", () => {
        for (const p of ["/", "/chat", "/chat/42", "/planning-poker", "/planning-poker/new", "/admin/users", "/admin/stats", "/auth-gate", "/questions"]) {
            expect(showRightSidebar(p), p).toBe(false);
        }
    });

    it("does not match look-alike prefixes", () => {
        expect(showRightSidebar("/profilesx")).toBe(false);
    });
});
```

Run: `cd webapp && npx vitest run src/lib/layout.test.ts` -> FAIL (module not found).

- [ ] **Step 2: Implement `lib/layout.ts`**

Create `webapp/src/lib/layout.ts`:

```ts
/**
 * Right sidebar ("Popular models this week" + support button) is shown on profile pages only.
 * Chat (spec 5.1), poker rooms, admin and auth pages use the full width.
 */
export function showRightSidebar(pathname: string): boolean {
    return pathname === '/profiles' || pathname.startsWith('/profiles/');
}
```

Run: `cd webapp && npx vitest run src/lib/layout.test.ts` -> 3 passed.

- [ ] **Step 3: Rewrite `RightSidebar.tsx`**

Replace the whole file `webapp/src/components/RightSidebar.tsx` with:

```tsx
'use client';

import {usePathname} from "next/navigation";
import PopularModels from "@/components/PopularModels";
import SupportMeButton from "@/components/SupportMeButton";
import {showRightSidebar} from "@/lib/layout";

/** Right sidebar. Visibility rule: see `showRightSidebar` in `@/lib/layout`. */
export default function RightSidebar() {
    const pathname = usePathname();

    if (!showRightSidebar(pathname)) return null;

    return (
        <aside className='basis-1/5 shrink-0 max-w-[280px] px-4 pt-4 bg-content1 overflow-y-auto'>
            <div className='flex flex-col gap-5'>
                <PopularModels/>
                <SupportMeButton variant="prominent" />
            </div>
        </aside>
    );
}
```

- [ ] **Step 4: `SideMenu.tsx` — drop the Questions item**

In `webapp/src/components/SideMenu.tsx`:
- change `import {GraduationCap, Dices} from "@/components/animated-icons";` to `import {Dices} from "@/components/animated-icons";`
- delete the line `{key: 'home', icon: GraduationCap, text: 'Questions', href: '/questions'},` so `navLinks` has exactly the `chat` and `poker` entries.

- [ ] **Step 5: Admin, proxy, copy**

- `webapp/src/app/(main)/admin/layout.tsx`: `redirect('/questions')` -> `redirect('/chat')`.
- `webapp/src/app/(main)/admin/AdminNav.tsx`: change the lucide import to `import {Users, Shield, Activity} from "lucide-react";` and delete the `{key: '/admin/tags', label: 'Tags', icon: Tag},` entry.
- `webapp/src/proxy.ts`: in `config.matcher` delete the two lines `'/questions/ask',` and `'/questions/:id/edit',` (the redirect in `next.config.ts` runs first, so these never match). Resulting matcher: `'/session', '/admin/:path*', '/chat', '/chat/:path*'`.
- `webapp/src/app/(main)/auth-gate/page.tsx`: replace the two lines `Sign in to access all features including asking questions,` / `voting, and managing your profile.` with `Sign in to chat with models, track your usage, and manage your profile.` (keep it inside the same `<p>`).
- `webapp/src/app/(auth)/signup/page.tsx`: `Join our community and start asking questions` -> `Create an account to start chatting`.
- `webapp/src/app/(main)/admin/users/UsersTable.tsx`: replace `delete their profile, questions, answers, and votes.` with `delete their profile, chats and statistics.`; replace `All their data (profiles, questions, answers, votes) will be permanently removed.` with `All their data (profile, chats, statistics) will be permanently removed.`
- `webapp/src/lib/actions/profile-actions.ts`: delete the line `revalidatePath('/questions');` inside `editProfile`.

- [ ] **Step 6: Verify**

Run: `cd webapp && npx tsc --noEmit` -> no output (the Q&A pages still compile).
Run: `cd webapp && npm test 2>&1 | tail -5` -> all pass (117 + 5 new).
Run: `cd webapp && grep -n "questions" src/proxy.ts src/components/SideMenu.tsx src/components/RightSidebar.tsx "src/app/(main)/admin/layout.tsx" "src/app/(main)/admin/AdminNav.tsx" src/lib/actions/profile-actions.ts` -> no output.

- [ ] **Step 7: Commit**

```bash
git add webapp/src
git commit -m "refactor(webapp): unlink Q&A from nav, sidebar, admin and proxy"
```

---

### Task 3: Webapp — delete Q&A routes and their exclusive consumers (Haiku)

**Files (all deleted):**
- `webapp/src/app/(main)/questions/` (entire directory: `page.tsx`, `QuestionCard.tsx`, `QuestionsHeader.tsx`, `ask/{page,QuestionForm}.tsx`, `[id]/{page,AnswerContent,AnswerFooter,AnswerForm,AnswersHeader,DeleteQuestionButton,QuestionContent,QuestionDetailedHeader,QuestionFooter,VotingButtons}.tsx`, `[id]/edit/page.tsx`)
- `webapp/src/components/nav/SearchInput.tsx`
- `webapp/src/components/AuthorBadge.tsx`
- `webapp/src/components/rte/MenuBar.tsx`, `webapp/src/components/rte/RichTextEditor.tsx`
- `webapp/src/lib/actions/question-actions.ts`
- `webapp/src/lib/hooks/useAnswerStore.ts`
- `webapp/src/lib/schemas/questionSchema.ts`, `webapp/src/lib/schemas/answerSchema.ts`

- [ ] **Step 1: Prove the consumers are exactly this set (before deleting)**

Run from `webapp/`:
```bash
grep -rln "question-actions\|AuthorBadge\|components/rte\|RichTextEditor\|useAnswerStore\|questionSchema\|answerSchema\|nav/SearchInput" src | sort
```
Expected: every path printed is inside the delete list above (the files themselves or other deleted files); **no** file outside it. If any surviving file appears, stop and report it.

- [ ] **Step 2: Delete**

```bash
cd /Users/vmelnichenko/personal/overflow-phase4/webapp
git rm -r "src/app/(main)/questions" src/components/rte
git rm src/components/nav/SearchInput.tsx src/components/AuthorBadge.tsx src/lib/actions/question-actions.ts src/lib/hooks/useAnswerStore.ts src/lib/schemas/questionSchema.ts src/lib/schemas/answerSchema.ts
```

- [ ] **Step 3: Verify**

Run: `npx tsc --noEmit` -> no output. (If errors name a file that imported a deleted module, that file was missed in Step 1; fix by deleting the import only if it is Q&A-specific, otherwise report.)
Run: `npm test 2>&1 | tail -5` -> all pass.
Run: `npm run lint:design 2>&1 | tail -2` -> `design-system lint passed`.
Run: `grep -rn "/questions" src` -> only `src/lib/legacy-redirects.test.ts` and `src/lib/layout.test.ts` hits (test fixtures).

- [ ] **Step 4: Commit**

```bash
git add -A webapp
git commit -m "feat(webapp): remove Q&A pages, rich-text editor and search box"
```

---

### Task 4: Webapp — delete tags (Haiku)

**Files:**
- Delete: `webapp/src/app/(main)/admin/tags/` (`page.tsx`, `AddTagForm.tsx`, `TagRow.tsx`, `TagsTable.tsx`), `webapp/src/lib/actions/tag-actions.ts`, `webapp/src/lib/hooks/useTagStore.ts`, `webapp/src/lib/schemas/tagSchema.ts`, `webapp/src/components/TrendingTags.tsx`
- Modify: `webapp/src/components/Providers.tsx`

- [ ] **Step 1: Edit `Providers.tsx` first (it is the last consumer of the tag store)**

Replace the whole file `webapp/src/components/Providers.tsx` with:

```tsx
'use client';

import {ReactNode} from "react";
import {useRouter} from "next/navigation";
import {ThemeProvider} from "next-themes";
import ThemeSyncer from "@/components/ThemeSyncer";
import {Toast, RouterProvider} from '@heroui/react';

export default function Providers({children}: {children: ReactNode}) {
    const router = useRouter();

    return (
        <RouterProvider navigate={router.push}>
            <div className="h-full flex flex-col">
                <Toast.Provider placement="bottom end" />
                <ThemeProvider
                    attribute='class'
                    defaultTheme='system'
                    enableSystem
                    storageKey='overflow-theme'
                >
                    <ThemeSyncer />
                    {children}
                </ThemeProvider>
            </div>
        </RouterProvider>
    );
}
```

- [ ] **Step 2: Prove consumers**

Run from `webapp/`: `grep -rln "tag-actions\|useTagStore\|tagSchema\|TrendingTags\|admin/tags" src | sort`
Expected: only files in the delete list (`RightSidebar.tsx` no longer imports TrendingTags after Task 2).

- [ ] **Step 3: Delete**

```bash
git rm -r "src/app/(main)/admin/tags"
git rm src/lib/actions/tag-actions.ts src/lib/hooks/useTagStore.ts src/lib/schemas/tagSchema.ts src/components/TrendingTags.tsx
```

- [ ] **Step 4: Verify**

`npx tsc --noEmit` -> no output (note: `Tag`/`TrendingTag` types still exist in `types/index.ts` until Task 6; that is fine).
`npm test 2>&1 | tail -4` -> pass. `npm run lint:design 2>&1 | tail -1` -> passed.

- [ ] **Step 5: Commit**

```bash
git add -A webapp
git commit -m "feat(webapp): remove tags admin, tag store and trending tags widget"
```

---

### Task 5: Webapp — delete top users, profile map, dead actions (Haiku)

**Files:**
- Delete: `webapp/src/components/TopUsers.tsx`, `webapp/src/lib/profiles.ts`
- Modify: `webapp/src/lib/actions/profile-actions.ts`

- [ ] **Step 1: Prove `fetchProfileMap` and `getUserProfiles` have no live callers**

Run from `webapp/`: `grep -rn "fetchProfileMap\|lib/profiles\|getUserProfiles\|getTopUsers\|TopUsers" src`
Expected hits only in: `src/components/TopUsers.tsx`, `src/lib/profiles.ts`, `src/lib/actions/profile-actions.ts`. Nothing else.

- [ ] **Step 2: Edit `profile-actions.ts`**

- Change the type import line to `import {Profile, ThemePreference} from "@/lib/types";` (drop `FetchResponse`, `TopUser`, `TopUserWithProfile`).
- Delete the import `import {fetchProfileMap} from "@/lib/profiles";`.
- Delete the whole `getUserProfiles` function (the one defaulting `sortBy` to `'reputation'`).
- Delete the whole `getTopUsers` function (last function in the file).

- [ ] **Step 3: Delete files**

```bash
git rm src/components/TopUsers.tsx src/lib/profiles.ts
```

- [ ] **Step 4: Verify**

`npx tsc --noEmit` -> no output. `npm test 2>&1 | tail -4` -> pass. `grep -rn "fetchProfileMap\|getTopUsers\|getUserProfiles" src` -> no output.

- [ ] **Step 5: Commit**

```bash
git add -A webapp
git commit -m "feat(webapp): remove top users widget, profile map and unused profile actions"
```

---

### Task 6: Webapp — types cleanup and reputation removal (Haiku)

**Files:**
- Modify: `webapp/src/lib/types/index.ts`, `webapp/src/lib/types/next-auth.d.ts`, `webapp/src/lib/auth/jwt-callback.ts`, `webapp/src/lib/auth/credentials-provider.ts`, `webapp/src/lib/auth/token-utils.ts`, `webapp/src/app/(main)/admin/users/UsersTable.tsx`, `webapp/src/app/(main)/admin/users/UserRow.tsx`

- [ ] **Step 1: `types/index.ts`**

Delete these type declarations entirely: `QuestionParams`, `Question`, `Answer`, `Tag`, `TrendingTag`, `VoteRecord`, `Vote`, `TopUser`, `TopUserWithProfile`. In `Profile`, delete the line `reputation: number`. Keep `PaginatedResult`, `ThemePreference`, `Profile`, `FetchResponse` and the whole Planning Poker section.

- [ ] **Step 2: `next-auth.d.ts`**

Delete the three `reputation: number;` lines (in `Session.user`, `User`, and `JWT.user`).

- [ ] **Step 3: `jwt-callback.ts`**

- `applyProfile` signature -> `profile: { displayName?: string; avatarUrl?: string | null }` and delete the line `token.user.reputation = profile.reputation ?? token.user.reputation;`.
- In `onCredentialsSignIn`, delete `reputation: user.reputation,`.
- In `onKeycloakSignIn`'s default object, delete `reputation: 0,`.
- Comments: `(displayName/reputation)` -> `(displayName)` (two occurrences, around the profile-refresh interval and the refresh branch).

- [ ] **Step 4: `credentials-provider.ts` and `token-utils.ts`**

- Open `webapp/src/lib/auth/credentials-provider.ts`, find `reputation: profile?.reputation || 0,` (around line 95) and delete that line.
- `token-utils.ts` doc comment: `(source of truth for displayName/reputation/avatar)` -> `(source of truth for displayName/avatar)`.

- [ ] **Step 5: Admin users table**

In `UsersTable.tsx`: delete `<th className="text-right px-4 py-3 font-medium w-28">Reputation</th>`; change the empty-state `colSpan={8}` to `colSpan={7}`.
In `UserRow.tsx`: delete the `<td className="px-4 py-3 text-right"> <Chip ...>{profile.reputation}</Chip> </td>` cell; change the edit-mode `<td colSpan={4} ...>` to `colSpan={3}`; delete the now-unused import `import {Chip} from '@heroui/react';` (verify `Chip` has no other use in the file with `grep -n Chip UserRow.tsx` -> no output).

- [ ] **Step 6: Verify**

`npx tsc --noEmit` -> no output. `npm test 2>&1 | tail -4` -> pass. `npm run lint:design 2>&1 | tail -1` -> passed.
`grep -rni "reputation" src` -> no output.
`grep -rnE "\b(Question|Answer|TrendingTag|TopUser|VoteRecord)\b" src --include=*.ts --include=*.tsx` -> no output (word-boundary match; `PlanningPoker*` names are unaffected).

- [ ] **Step 7: Commit**

```bash
git add -A webapp
git commit -m "refactor(webapp): drop Q&A types and reputation from profile, session and admin"
```

---

### Task 7: Webapp — html helpers, TipTap deps, lint legacy list, unused icons (Haiku)

**Files:**
- Delete: `webapp/src/lib/html.ts`, `webapp/src/components/animated-icons/{Flame,Trophy,TrendingUp,Tag,GraduationCap}.tsx`
- Modify: `webapp/src/lib/util.ts`, `webapp/src/components/animated-icons/index.ts`, `webapp/package.json`, `webapp/package-lock.json`, `webapp/scripts/lint-design.mjs`, `webapp/scripts/lint-design.test.mjs`

- [ ] **Step 1: HTML helpers**

Prove no consumers: `grep -rn "stripHtmlTags\|htmlToExcerpt\|extractPublicIdsFromHtml\|lib/html" src` -> hits only in `src/lib/html.ts` and `src/lib/util.ts`.
Then `git rm src/lib/html.ts`, delete the line `export { stripHtmlTags, htmlToExcerpt, extractPublicIdsFromHtml } from './html';` and the doc line `*   @/lib/html    — stripHtmlTags, htmlToExcerpt, extractPublicIdsFromHtml` from `src/lib/util.ts`.

- [ ] **Step 2: Unused animated icons**

For each of `Flame Trophy TrendingUp Tag GraduationCap`: run `grep -rnw "<Name>" src | grep -v "components/animated-icons/"` and confirm no output (word match; after Tasks 4/6 there should be none). Then:
```bash
git rm src/components/animated-icons/Flame.tsx src/components/animated-icons/Trophy.tsx src/components/animated-icons/TrendingUp.tsx src/components/animated-icons/Tag.tsx src/components/animated-icons/GraduationCap.tsx
```
and delete the five matching `export {...}` lines from `src/components/animated-icons/index.ts`. If any icon still has a consumer, keep it and report. (`LayoutGrid`/`Sparkles` were unused before this phase and are not Q&A; leave them.)

- [ ] **Step 3: TipTap dependencies**

Prove: `grep -rn "tiptap" src` -> no output. Then:
```bash
npm uninstall @tiptap/extension-image @tiptap/pm @tiptap/react @tiptap/starter-kit
```
Expected: `package.json` loses exactly those four lines; `package-lock.json` is updated. Do **not** remove `@tailwindcss/typography`.

- [ ] **Step 4: Remove the lint-design legacy ignore list**

In `scripts/lint-design.mjs` delete the comment + `const LEGACY_QA_PATHS = [...]` block, the exported `isIgnoredPath` function, and the line `if (isIgnoredPath(rel)) continue;` (around line 145). In `scripts/lint-design.test.mjs` change the import to `import {findViolations} from "./lint-design.mjs";` and delete the two `it(...)` blocks titled "skips legacy Q&A paths with Windows separators" and "skips legacy Q&A paths".
Check no other use: `grep -rn "isIgnoredPath\|LEGACY_QA" scripts src` -> no output.

- [ ] **Step 5: Verify**

`npx tsc --noEmit` -> no output. `npm test 2>&1 | tail -5` -> pass. `npm run lint:design 2>&1 | tail -2` -> `design-system lint passed` (this now scans the former Q&A paths too; they no longer exist). `npm run lint 2>&1 | tail -5` -> no errors attributable to touched files (report pre-existing warnings but do not fix them).
`git diff --stat package.json` -> 4 deletions only.

- [ ] **Step 6: Commit**

```bash
git add -A webapp
git commit -m "chore(webapp): remove html helpers, TipTap deps, lint legacy list and unused icons"
```

---

### Task 8: `webapp/STYLE.md` stale references (Haiku)

Phase 5 owns the light-theme ladder rewrite (spec 6e). This task only removes names of deleted components.

**Files:** Modify `webapp/STYLE.md`.

- [ ] **Step 1: Edits**

- Line ~159 (level-3 table row): change `Active nav item, selected option, stats sidebar, tag chips` -> `Active nav item, selected option, stats sidebar`.
- §1.3 tree (lines ~169-170): `question cards, CTA panels, sidebar widgets (TrendingTags, TopUsers)` -> `cards, CTA panels, sidebar widgets (PopularModels)`; `stats column inside QuestionCard, tag chips, active nav item,` -> `inner wells, active nav item,`.
- §1.5 violations table: delete the three rows mentioning `questions/page.tsx` (two rows) and `TrendingTags` / `TopUsers` (one row).
- §7.2 "Question list": retitle `### 7.2 Card list on canvas`; replace the diagram label `← question card (raised off canvas)` with `← card (raised off canvas)`, `← stats column (lighter inner layer)` with `← inner well (lighter inner layer)`, and in the TSX snippet replace `<QuestionCard question={question} />` with `{/* card content */}` and the comment `{/* Stats column inside card — one step lighter */}` with `{/* Inner well inside card — one step lighter */}` and `{/* votes / answers / views */}` with `{/* secondary info */}`.
- §7.4: retitle `### 7.4 Sidebar widgets (PopularModels)`.
- §7.11 "Tag chips": read the section; if it documents only tag chips of the removed tags feature, delete the whole section; otherwise retitle generically. Report which you did.

- [ ] **Step 2: Verify**

`grep -n -i "QuestionCard\|TrendingTags\|TopUsers\|questions/page\|tag chips" webapp/STYLE.md` -> no output.

- [ ] **Step 3: Commit**

```bash
git add webapp/STYLE.md
git commit -m "docs(webapp): drop references to removed Q&A components from STYLE.md"
```

---

## Part B — Backend

### Task 9: ProfileService + EstimationService — remove reputation (Sonnet)

Webapp no longer reads `reputation` (Task 6), so the field can go. Contract types are removed later (Task 14); this task removes their ProfileService consumer first.

**Files:**
- Modify: `Overflow.ProfileService/Models/UserProfile.cs`, `DTOs/ProfileDto.cs`, `DTOs/ProfileSummaryDto.cs`, `Features/Profiles/Queries/ProfileQueries.cs`, `Features/Profiles/Queries/GetAdminUsers.cs`, `Features/Profiles/Commands/AdminUpdateUser.cs`, `Controllers/ProfilesController.cs`, `Overflow.EstimationService/Clients/ProfileServiceClient.cs`
- Delete: `Overflow.ProfileService/MessageHandlers/UserReputationChangedHandler.cs`
- Create: `Overflow.ProfileService/Data/Migrations/<timestamp>_RemoveReputation.cs` (+ `.Designer.cs`, updated `ProfileDbContextModelSnapshot.cs`) via `dotnet ef`

- [ ] **Step 1: Edit code**

- `UserProfile.cs`: delete `public int Reputation { get; set; }`.
- `ProfileDto.cs`: delete the `int Reputation,` parameter. Result: `ProfileDto(string UserId, string DisplayName, string? Email, string? Description, string? AvatarUrl, DateTime JoinedAt, ThemePreference ThemePreference)`.
- `ProfileSummaryDto.cs`: `public record ProfileSummaryDto(string UserId, string DisplayName, string? AvatarUrl);`
- `ProfileQueries.cs`: replace `GetProfilesQuery` and `GetProfilesHandler` with

```csharp
public record GetProfilesQuery : IQuery<List<ProfileDto>>;

public class GetProfilesHandler(ProfileDbContext db) : IRequestHandler<GetProfilesQuery, List<ProfileDto>>
{
    public async Task<List<ProfileDto>> Handle(GetProfilesQuery request, CancellationToken cancellationToken)
    {
        return await db.UserProfiles.AsNoTracking()
            .OrderBy(x => x.DisplayName)
            .Select(x => new ProfileDto(x.Id, x.DisplayName, x.Email, x.Description, x.AvatarUrl, x.JoinedAt,
                x.ThemePreference))
            .ToListAsync(cancellationToken);
    }
}
```
  In `GetProfileByIdHandler` drop `profile.Reputation,` from the `new ProfileDto(...)` call; in `GetProfileBatchHandler` use `new ProfileSummaryDto(x.Id, x.DisplayName, x.AvatarUrl)`.
- `ProfilesController.cs`: `GetProfiles(string? sortBy)` -> `GetProfiles()` and `new GetProfilesQuery(sortBy)` -> `new GetProfilesQuery()`.
- `GetAdminUsers.cs`: `query.OrderByDescending(x => x.Reputation)` -> `query.OrderBy(x => x.DisplayName)`; in the `Select` drop `x.Reputation,`.
- `AdminUpdateUser.cs` (around line 36): drop `profile.Reputation,` from the `new ProfileDto(...)` call.
- `Overflow.EstimationService/Clients/ProfileServiceClient.cs:95`: `private record ProfileResponse(string UserId, string DisplayName, string? AvatarUrl);`
- `git rm Overflow.ProfileService/MessageHandlers/UserReputationChangedHandler.cs`

- [ ] **Step 2: Build**

Run: `dotnet build Overflow.slnx 2>&1 | tail -5` -> `Build succeeded.` 0 errors. (Fix any other `.Reputation` / `ProfileDto(` constructor call the compiler reports; each is a mechanical argument removal.)

- [ ] **Step 3: Generate the migration**

Run from the repo root: `dotnet ef migrations add RemoveReputation --project Overflow.ProfileService --context ProfileDbContext`
Expected: `Done.` and new files in `Overflow.ProfileService/Data/Migrations/`. If the `dotnet ef` tool is missing, report it as a blocker (do not hand-write the designer/snapshot).
Open the generated `*_RemoveReputation.cs` and confirm `Up` contains exactly `migrationBuilder.DropColumn(name: "Reputation", table: "UserProfiles");` and `Down` re-adds it as `integer` `nullable: false, defaultValue: 0`. The snapshot must no longer contain `Reputation`. Run `grep -n Reputation Overflow.ProfileService/Data/Migrations/ProfileDbContextModelSnapshot.cs` -> no output.

- [ ] **Step 4: Test**

Run: `dotnet build Overflow.slnx 2>&1 | tail -3` then `dotnet test Overflow.slnx --no-build 2>&1 | grep -E "Passed!|Failed!"` -> three `Passed!` lines, no `Failed!`.
Run: `grep -rn -i "reputation" Overflow.ProfileService Overflow.EstimationService --include=*.cs | grep -v "Migrations/"` -> no output. (README mentions are fixed in Task 21.)

- [ ] **Step 5: Commit**

```bash
git add Overflow.ProfileService Overflow.EstimationService
git commit -m "feat(profile): remove reputation field, handler and sort (drops column)"
```

---

### Task 10: StatsService — remove Q&A projections, handlers, endpoints (Haiku)

**Files:**
- Delete: `Overflow.StatsService/Controllers/StatsController.cs`, `Features/Stats/Queries/StatsQueries.cs`, `MessageHandlers/QuestionCreatedHandler.cs`, `MessageHandlers/UserReputationChangeHandler.cs`, `Projections/TrendingTagsProjection.cs`, `Projections/TopUsersProjection.cs`, `Models/TagDailyUsage.cs`, `Models/UserDailyReputation.cs`
- Modify: `Overflow.StatsService/Program.cs`, `Overflow.StatsService/MessageHandlers/UserDeletedHandler.cs`, `tests/Overflow.StatsService.Tests/Integration/UserDeletedHandlerTests.cs`

- [ ] **Step 1: Delete**

```bash
cd /Users/vmelnichenko/personal/overflow-phase4
git rm Overflow.StatsService/Controllers/StatsController.cs Overflow.StatsService/Features/Stats/Queries/StatsQueries.cs Overflow.StatsService/MessageHandlers/QuestionCreatedHandler.cs Overflow.StatsService/MessageHandlers/UserReputationChangeHandler.cs Overflow.StatsService/Projections/TrendingTagsProjection.cs Overflow.StatsService/Projections/TopUsersProjection.cs Overflow.StatsService/Models/TagDailyUsage.cs Overflow.StatsService/Models/UserDailyReputation.cs
```
(`Features/Stats/` becomes empty and disappears; `ChatStatsController` and `Features/Chat/**` stay.)

- [ ] **Step 2: Replace `Program.cs`**

Write `Overflow.StatsService/Program.cs` as:

```csharp
using JasperFx.Events;
using Marten;
using Overflow.Common.CommonExtensions;
using Overflow.ServiceDefaults;
using Overflow.StatsService.Extensions;
using Overflow.StatsService.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.AddEnvVariablesAndConfigureSecrets();
builder.ConfigureKeycloakFromSettings();
builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.AddServiceDefaults();
builder.AddKeyCloakAuthentication();
builder.Services.AddCommandFlow(typeof(Program).Assembly);
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddHealthChecks()
    .AddRabbitMqHealthCheck();

await builder.UseWolverineWithRabbitMqAsync(opts => { opts.ApplicationAssembly = typeof(Program).Assembly; });

var connString = builder.Configuration.GetConnectionString("statDb")!;
await connString.EnsurePostgresDatabaseExistsAsync();
builder.Services.AddSingleton(new StatsWriteGate(connString));

builder.Services.AddMarten(opts =>
{
    opts.Connection(connString);
    opts.Events.StreamIdentity = StreamIdentity.AsString;

    opts.ConfigureChatStats();
}).UseLightweightSessions();

builder.AddFusionCacheWithRedis();

var app = builder.Build();

if (!app.Environment.IsProduction())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapDefaultEndpoints();

app.Run();
```

- [ ] **Step 3: Replace `MessageHandlers/UserDeletedHandler.cs`**

```csharp
using Marten;
using Overflow.Contracts;
using Overflow.StatsService.Models;

namespace Overflow.StatsService.MessageHandlers;

public class UserDeletedHandler
{
    public static async Task Handle(UserDeleted message, IDocumentSession session,
        ILogger<UserDeletedHandler> logger, CancellationToken ct)
    {
        // Personal chat statistics: per-user daily docs + DAU markers, and the user's event stream.
        // ModelDailyStats / GlobalDailyStats hold no personal data and are kept.
        session.DeleteWhere<UserDailyChatStats>(x => x.UserId == message.UserId);
        session.DeleteWhere<DailyActiveUser>(x => x.UserId == message.UserId);
        session.Events.ArchiveStream(message.UserId);
        await session.SaveChangesAsync(ct);

        logger.LogInformation("UserDeleted cleanup: removed chat statistics and archived stream for {UserId}", message.UserId);
    }
}
```

- [ ] **Step 4: Update `UserDeletedHandlerTests.cs`**

At both call sites (around lines 31/34 and 52/55): delete the line `using var cache = new FusionCache(new FusionCacheOptions());` and change `UserDeletedHandler.Handle(new UserDeleted(...), s, cache, logger, default)` to `UserDeletedHandler.Handle(new UserDeleted(...), s, logger, default)`. Delete the `using ZiggyCreatures...` lines at the top if `grep -n "FusionCache" tests/Overflow.StatsService.Tests/Integration/UserDeletedHandlerTests.cs` then shows no other use.

- [ ] **Step 5: Build and test**

Run: `dotnet build Overflow.slnx 2>&1 | tail -4` -> `Build succeeded.` (The shared `CacheKeys.TrendingTags/TopUsers` constants still exist; they go in Task 14.)
Run: `dotnet test tests/Overflow.StatsService.Tests --no-build 2>&1 | grep -E "Passed!|Failed!|Skipped"` -> `Passed! ... Passed: 60` (no skips; if Docker is down the Marten tests skip: flag as environment blocker).
Run: `grep -rnE "QuestionCreated|UserReputationChanged|TagDailyUsage|UserDailyReputation|TrendingTags|TopUsers" Overflow.StatsService tests/Overflow.StatsService.Tests --include=*.cs` -> no output.

- [ ] **Step 6: Commit**

```bash
git add -A Overflow.StatsService tests/Overflow.StatsService.Tests
git commit -m "feat(stats): remove Q&A projections, handlers and endpoints"
```

---

### Task 11: AppHost — remove Typesense, Q&A services, databases and routes (Haiku)

**Files:** Modify `Overflow.AppHost/AppHost.cs`, `Overflow.AppHost/appsettings.Development.json`.

- [ ] **Step 1: Replace `AppHost.cs`**

Write `Overflow.AppHost/AppHost.cs` as (this is the current file minus Typesense, `questionDb`, `voteDb`, `question-svc`, `search-svc`, `vote-svc`, `data-seeder-svc` and the `/questions`, `/tags`, `/search`, `/votes` routes):

```csharp
var builder = DistributedApplication.CreateBuilder(args);

#pragma warning disable ASPIRECERTIFICATES001
var keycloak = builder
    .AddKeycloak("keycloak", 6001)
    .WithoutHttpsCertificate()
#pragma warning restore ASPIRECERTIFICATES001
    .WithDataVolume("keycloak-data")
    .WithEnvironment("KC_HTTP_ENABLED", "true")
    .WithEnvironment("KC_HOSTNAME_STRICT", "false")
    .WithEnvironment("KC_PROXY_HEADERS", "xforwarded")
    .WithEnvironment("VIRTUAL_HOST", "id.overflow.local")
    .WithEnvironment("VIRTUAL_PORT", "8080");

var postgres = builder
    .AddPostgres("postgres", port: 5432)
    .WithDataVolume("postgres-data")
    .WithPgWeb();

var profileDb = postgres.AddDatabase("profileDb");
var statDb = postgres.AddDatabase("statDb");
var estimationDb = postgres.AddDatabase("estimationDb");
var chatDb = postgres.AddDatabase("chatDb");

var rabbitmq = builder.AddRabbitMQ("messaging")
    .WithDataVolume("rabbitmq-data")
    .WithManagementPlugin(port: 15672)
    .WithBindMount("./rabbitmq/enabled_plugins", "/etc/rabbitmq/enabled_plugins", isReadOnly: true);

#pragma warning disable ASPIRECERTIFICATES001
var redis = builder
    .AddRedis("redis")
    .WithRedisInsight()
    .WithoutHttpsCertificate()
#pragma warning restore ASPIRECERTIFICATES001
    .WithDataVolume("redis-data");

var ollama = builder.AddContainer("ollama", "ollama/ollama", "latest")
    .WithVolume("ollama-data", "/root/.ollama")
    .WithHttpEndpoint(port: 11434, targetPort: 11434, name: "ollama");

var ollamaReference = ollama.GetEndpoint("ollama");

var profileService = builder.AddDotnetProject("profile-svc", "../Overflow.ProfileService")
    .WithReference(keycloak)
    .WithReference(profileDb)
    .WithReference(rabbitmq)
    .WaitFor(keycloak)
    .WaitFor(profileDb)
    .WaitFor(rabbitmq);

var statService = builder.AddDotnetProject("stat-svc", "../Overflow.StatsService")
    .WithReference(keycloak)
    .WithReference(statDb)
    .WithReference(rabbitmq)
    .WithReference(redis, "stat-redis")
    .WaitFor(keycloak)
    .WaitFor(statDb)
    .WaitFor(rabbitmq)
    .WaitFor(redis);

var estimationService = builder.AddDotnetProject("estimation-svc", "../Overflow.EstimationService")
    .WithReference(keycloak)
    .WithReference(estimationDb)
    .WithReference(redis, "estimation-redis")
    .WithReference(profileService)
    .WaitFor(keycloak)
    .WaitFor(estimationDb)
    .WaitFor(redis);

var notificationService = builder.AddDotnetProject("notification-svc", "../Overflow.NotificationService")
    .WithReference(keycloak)
    .WithReference(rabbitmq)
    .WaitFor(keycloak)
    .WaitFor(rabbitmq);

var chatService = builder.AddDotnetProject("chat-svc", "../Overflow.ChatService")
    .WithReference(keycloak)
    .WithReference(chatDb)
    .WithReference(rabbitmq)
    .WithReference(redis, "chat-redis")
    .WithEnvironment("ChatProviders__Ollama__Url", ollamaReference)
    .WaitFor(keycloak)
    .WaitFor(chatDb)
    .WaitFor(rabbitmq)
    .WaitFor(redis)
    .WaitFor(ollama);

var yarp = builder
    .AddYarp("gateway")
    .WithHostPort(8001)
    .WithContainerRuntimeArgs("--add-host", "host.docker.internal:host-gateway")
    .WithConfiguration(yarpBuilder =>
    {
        yarpBuilder.AddRoute("/profiles/{**catch-all}", profileService);
        yarpBuilder.AddRoute("/stats/{**catch-all}", statService);
        yarpBuilder.AddRoute("/estimation/{**catch-all}", estimationService);
        yarpBuilder.AddRoute("/notifications/{**catch-all}", notificationService);
        yarpBuilder.AddRoute("/chats/{**catch-all}", chatService);
    });

var webapp = builder.AddJavaScriptApp("webapp", "../webapp", "dev")
    .WithReference(keycloak)
    .WithHttpEndpoint(env: "PORT", port: 3000, targetPort: 4000);

builder.Build().Run();
```

Note the first line `using Overflow.Common;` is intentionally gone (its only use was the Typesense key constant). If the compiler warns that `yarp` is now unused, drop the `var yarp =` assignment but keep the builder call.

- [ ] **Step 2: Remove the Typesense settings block**

In `Overflow.AppHost/appsettings.Development.json` delete the whole `"TypesenseOptions": { ... }` object **and the comma after the closing `}` of `KeycloakOptions`**, so the file ends `    ]\n  }\n}`. Validate: `python3 -c "import json;json.load(open('Overflow.AppHost/appsettings.Development.json'))"` -> no output.

- [ ] **Step 3: Build**

`dotnet build Overflow.slnx 2>&1 | tail -4` -> `Build succeeded.` Then `grep -n -i "typesense\|question\|vote\|search\|seeder" Overflow.AppHost/AppHost.cs Overflow.AppHost/appsettings.Development.json` -> no output.

- [ ] **Step 4: Commit**

```bash
git add Overflow.AppHost
git commit -m "feat(apphost): remove Typesense, Q&A services, databases and gateway routes"
```

---

### Task 12: Delete DataSeederService and its unit tests (Haiku)

**Files:**
- Delete: `Overflow.DataSeederService/` (whole dir), `tests/Overflow.UnitTests/AnswerHtmlRendererTests.cs`, `tests/Overflow.UnitTests/LlmJsonTests.cs`
- Modify: `Overflow.slnx`, `tests/Overflow.UnitTests/Overflow.UnitTests.csproj`

- [ ] **Step 1: Prove outside consumers**

Run: `grep -rln "DataSeeder" --include=*.cs --include=*.csproj --include=*.slnx --include=*.props . | grep -v "^./Overflow.DataSeederService/\|/obj/\|/bin/"`
Expected: exactly `./Overflow.slnx`, `./tests/Overflow.UnitTests/Overflow.UnitTests.csproj`, `./tests/Overflow.UnitTests/AnswerHtmlRendererTests.cs`, `./tests/Overflow.UnitTests/LlmJsonTests.cs`.

- [ ] **Step 2: Delete and edit**

```bash
git rm -r Overflow.DataSeederService
rm -rf Overflow.DataSeederService   # leftover untracked bin/ obj/
git rm tests/Overflow.UnitTests/AnswerHtmlRendererTests.cs tests/Overflow.UnitTests/LlmJsonTests.cs
```
In `Overflow.slnx` delete the line `<Project Path="Overflow.DataSeederService/Overflow.DataSeederService.csproj" />`. In `tests/Overflow.UnitTests/Overflow.UnitTests.csproj` delete the line `<ProjectReference Include="..\..\Overflow.DataSeederService\Overflow.DataSeederService.csproj"/>`.

- [ ] **Step 3: Build and test**

`dotnet build Overflow.slnx 2>&1 | tail -4` -> `Build succeeded.` If a remaining UnitTests file now fails to compile because it relied on a package that came transitively from DataSeeder (e.g. `Microsoft.Extensions.Http.Resilience`), add the missing `PackageReference` (no `Version=`) to `Overflow.UnitTests.csproj` and report it.
`dotnet test tests/Overflow.UnitTests --no-build 2>&1 | grep -E "Passed!|Failed!"` -> `Passed!` with a smaller total (25 minus the deleted AnswerHtmlRenderer/LlmJson tests; report the new number).

- [ ] **Step 4: Commit**

```bash
git add -A Overflow.slnx Overflow.DataSeederService tests/Overflow.UnitTests
git commit -m "feat: remove DataSeederService and its unit tests"
```

---

### Task 13: Delete VoteService, QuestionService, SearchService (Haiku)

**Files:** Delete the three project directories; modify `Overflow.slnx`.

- [ ] **Step 1: Prove outside consumers (code, not docs)**

Run: `grep -rlE "Overflow\.(Question|Vote|Search)Service" --include=*.cs --include=*.csproj --include=*.slnx --include=*.props . | grep -v "^./Overflow.\(Question\|Vote\|Search\)Service/\|/obj/\|/bin/"`
Expected: only `./Overflow.slnx`.

- [ ] **Step 2: Delete**

```bash
git rm -r Overflow.QuestionService Overflow.VoteService Overflow.SearchService
rm -rf Overflow.QuestionService Overflow.VoteService Overflow.SearchService
```
In `Overflow.slnx` delete the three lines for `Overflow.QuestionService`, `Overflow.SearchService`, `Overflow.VoteService` (leave `ChatService`, `EstimationService`, `NotificationService`, `ProfileService`, `StatsService`).

- [ ] **Step 3: Build and test**

`dotnet build Overflow.slnx 2>&1 | tail -4` -> `Build succeeded.`
`dotnet test Overflow.slnx --no-build 2>&1 | grep -E "Passed!|Failed!"` -> three `Passed!` lines (UnitTests, StatsService.Tests 60, ChatService.Tests 76), no `Failed!`.
`ls -d Overflow.*/ | sort` -> `Overflow.AppHost/ Overflow.ChatService/ Overflow.Common/ Overflow.Contracts/ Overflow.EstimationService/ Overflow.NotificationService/ Overflow.ProfileService/ Overflow.ServiceDefaults/ Overflow.StatsService/`.

- [ ] **Step 4: Commit**

```bash
git add -A Overflow.slnx Overflow.QuestionService Overflow.VoteService Overflow.SearchService
git commit -m "feat: remove QuestionService, VoteService and SearchService"
```

---

### Task 14: Contracts, Common and NuGet leftovers (Haiku)

**Files:**
- Delete: `Overflow.Contracts/{QuestionCreated,QuestionUpdated,QuestionDeleted,AnswerAccepted,AnswerCountUpdated,VoteCasted,VoteTargetType,UserReputationChanged,ReputationReason}.cs`, `Overflow.Contracts/Helpers/ReputationHelper.cs`, `Overflow.Common/Health/TypesenseHealthCheck.cs`
- Modify: `Overflow.Common/CommonExtensions/HealthCheckExtensions.cs`, `Overflow.Common/Overflow.Common.csproj`, `Overflow.Common/ConfigurationKeys.cs`, `Overflow.Common/CacheConstants.cs`, `Overflow.Common/CommonExtensions/WolverineExtensions.cs`, `Directory.Packages.props`, `Overflow.Contracts/README.md`

- [ ] **Step 1: Prove no consumers remain**

Run:
```bash
grep -rnE "QuestionCreated|QuestionUpdated|QuestionDeleted|AnswerAccepted|AnswerCountUpdated|VoteCasted|VoteTargetType|UserReputationChanged|ReputationReason|ReputationHelper|AddTypesenseHealthCheck|TypesenseHealthCheck|ConfigurationKeys\.Typesense|CacheKeys\.(QuestionList|QuestionDetail|TagList|TagValidation|TrendingTags|TopUsers)|CacheTags\.(QuestionList|TagList|TrendingTags|TopUsers)" Overflow.* tests --include=*.cs | grep -v "/obj/\|/bin/"
```
Expected: hits **only** in the files being deleted/edited in this task (`Overflow.Contracts/*`, `Overflow.Common/*`). Anything else: stop and report.

- [ ] **Step 2: Delete contract and health-check files**

```bash
git rm Overflow.Contracts/QuestionCreated.cs Overflow.Contracts/QuestionUpdated.cs Overflow.Contracts/QuestionDeleted.cs Overflow.Contracts/AnswerAccepted.cs Overflow.Contracts/AnswerCountUpdated.cs Overflow.Contracts/VoteCasted.cs Overflow.Contracts/VoteTargetType.cs Overflow.Contracts/UserReputationChanged.cs Overflow.Contracts/ReputationReason.cs Overflow.Contracts/Helpers/ReputationHelper.cs Overflow.Common/Health/TypesenseHealthCheck.cs
```

- [ ] **Step 3: Common edits**

- `HealthCheckExtensions.cs`: delete the `AddTypesenseHealthCheck` method (the block that calls `builder.AddCheck<Health.TypesenseHealthCheck>(name: "typesense", ... tags: ["ready", "search", "typesense"])`, including its XML doc comment if any).
- `Overflow.Common.csproj`: delete `<PackageReference Include="Typesense" />`.
- `ConfigurationKeys.cs`: delete the `public const string ...` constant whose value is `"TypesenseOptions:..."` (the last line of the class) and the blank line before it.
- `CacheConstants.cs`: replace the whole file with

```csharp
namespace Overflow.Common;

public static class CacheKeys
{
    public static string ChatPublic(int days) => $"stats:chat-public:{days}";
}

public static class CacheTags
{
    public const string ChatPublic = "chat-public";
}
```
- `WolverineExtensions.cs`: replace the two-line comment above `opts.ServiceLocationPolicy` with `// Wolverine 6 defaults to NotAllowed; some handlers rely on lambda-registered services, so keep the pre-6 behavior (service location with a warning).`

- [ ] **Step 4: NuGet package leftovers in `Directory.Packages.props`**

For each of `HtmlSanitizer`, `Typesense`, `Refit`, `Refit.HttpClientFactory`: run `grep -rn 'Include="<Name>"' --include=*.csproj . | grep -v /obj/`; if there is **no** `PackageReference`, delete its `<PackageVersion .../>` line. Also run this to find any other orphan, and remove those too (report them):
```bash
for p in $(grep -o 'PackageVersion Include="[^"]*"' Directory.Packages.props | cut -d'"' -f2); do grep -rq "Include=\"$p\"" --include=*.csproj . || echo "ORPHAN $p"; done
```
Expected after cleanup: no `ORPHAN` line for `HtmlSanitizer`, `Typesense`, `Refit`, `Refit.HttpClientFactory`. (Packages used only via `GlobalPackageReference`/transitive pins may legitimately show as orphans — report them, do not delete unknowns.)

- [ ] **Step 5: Contracts README**

In `Overflow.Contracts/README.md` replace everything from the `## Events` heading up to (not including) `## Possible Improvements` with:

```markdown
## Events

| Contract               | Publisher                       | Subscribers                              |
|------------------------|---------------------------------|------------------------------------------|
| `ChatTopicCreated`     | ChatService                     | StatsService                             |
| `ChatTopicDeleted`     | ChatService                     | StatsService                             |
| `ChatMessageCompleted` | ChatService                     | StatsService, ChatService (auto-title)   |
| `ChatMessageRated`     | ChatService                     | StatsService                             |
| `UserDeleted`          | ProfileService                  | ChatService, StatsService, ProfileService |
| `SendNotification`     | webapp flows via NotificationService API | NotificationService             |

All are published through the Wolverine durable outbox and routed by `UseConventionalRouting()`.

---
```
Before saving, verify the two non-chat publisher cells with `grep -rn "PublishAsync(new UserDeleted\|PublishAsync(new SendNotification\|new SendNotification(" Overflow.* --include=*.cs | grep -v /obj/` and correct them to the real publishers.
Then in `## Possible Improvements` change the example `QuestionCreatedV2` to `ChatMessageCompletedV2`; and replace the `**Event flow example:**` code block under `## Usage` with:

```
chat-svc ──► ChatMessageCompleted ──► stats-svc (daily stats), chat-svc (auto-title)
         ──► ChatTopicCreated / ChatTopicDeleted / ChatMessageRated ──► stats-svc
```

- [ ] **Step 6: Build, test, grep**

`dotnet build Overflow.slnx 2>&1 | tail -4` -> `Build succeeded.`; `dotnet test Overflow.slnx --no-build 2>&1 | grep -E "Passed!|Failed!"` -> all `Passed!`.
`ls Overflow.Contracts/*.cs` -> `AdminUserUpdated.cs ChatEnums.cs ChatMessageCompleted.cs ChatMessageRated.cs ChatTopicCreated.cs ChatTopicDeleted.cs NotificationChannel.cs NotificationTemplate.cs SendNotification.cs UserDeleted.cs`.
`grep -rniE "typesense|HtmlSanitizer" Overflow.* Directory.Packages.props --include=*.cs --include=*.csproj --include=*.props --include=*.json | grep -v "/obj/\|/bin/"` -> no output.

- [ ] **Step 7: Commit**

```bash
git add -A Overflow.Contracts Overflow.Common Directory.Packages.props
git commit -m "chore: remove Q&A contracts, Typesense health check and orphaned packages"
```

---

### Task 15: NotificationService Welcome email copy (Haiku)

**Files:** Modify `Overflow.NotificationService/Templates/Html/Welcome.html`, `Overflow.NotificationService/Templates/Text/Welcome.txt`.

- [ ] **Step 1: Find and replace**

Run: `grep -n -i "question\|answer" Overflow.NotificationService/Templates/Html/Welcome.html Overflow.NotificationService/Templates/Text/Welcome.txt`
In `Welcome.html` (line ~32) the sentence reads `Your account has been created. You're ready to ask questions, share answers, and join the ...` — rewrite the clause to `Your account has been created. You're ready to chat with models, track your usage, and join the ...` keeping the rest of the sentence unchanged. Apply the equivalent change to the matching sentence in `Welcome.txt` if the grep shows one.

- [ ] **Step 2: Verify**

`grep -rn -i "question\|answer\|ask " Overflow.NotificationService/Templates` -> no output. `dotnet build Overflow.slnx 2>&1 | tail -3` -> `Build succeeded.`

- [ ] **Step 3: Commit**

```bash
git add Overflow.NotificationService
git commit -m "docs(notification): reword welcome email for the chat product"
```

---

## Part C — Infra

### Task 16: k8s base, overlays and ingress (Haiku)

`kubectl apply -k` does **not** prune: removing manifests here stops future deploys from re-creating the workloads but does **not** delete them in the cluster (see Operator follow-up).

**Files:**
- Delete: `k8s/base/question-svc/`, `k8s/base/search-svc/`, `k8s/base/vote-svc/`, `k8s/base/data-seeder-svc/`
- Modify: `k8s/overlays/staging/kustomization.yaml`, `k8s/overlays/production/kustomization.yaml`, `k8s/overlays/staging/ingress.yaml`, `k8s/overlays/production/ingress.yaml`, `k8s/base/profile-svc/kustomization.yaml`, `k8s/base/stats-svc/deployment.yaml`, `k8s/base/stats-svc/kustomization.yaml`

- [ ] **Step 1: Capture the baseline render**

Run: `kubectl kustomize k8s/overlays/staging > /tmp/staging-before.yaml && kubectl kustomize k8s/overlays/production > /tmp/production-before.yaml && grep -c "^kind:" /tmp/staging-before.yaml /tmp/production-before.yaml` (note the counts). If `kubectl kustomize` fails for an unrelated reason, report it and fall back to `python3 -c "import yaml,sys; list(yaml.safe_load_all(open(sys.argv[1])))" <file>` per edited file.

- [ ] **Step 2: Delete base dirs**

```bash
git rm -r k8s/base/question-svc k8s/base/search-svc k8s/base/vote-svc k8s/base/data-seeder-svc
```

- [ ] **Step 3: Overlay kustomizations (both files, same edits)**

In each of `k8s/overlays/{staging,production}/kustomization.yaml`:
- under `resources:` delete the lines for `../../base/question-svc`, `../../base/search-svc`, `../../base/vote-svc`, `../../base/data-seeder-svc` (keep inline comments on the other lines).
- under `images:` delete the four 3-line entries whose `name:` is `ghcr.io/placeholder/overflow-question`, `-search`, `-vote`, `-data-seeder`.
- under `replicas:` delete the four 2-line entries `question-svc`, `search-svc`, `vote-svc`, `data-seeder-svc`.
- header comment line `# - Typesense:  typesense.infra-production.svc.cluster.local:8108` -> delete. In staging, `../../base/profile-svc       # User profiles and reputation` -> `# User profiles`.

- [ ] **Step 4: Ingress documents (script, both overlays)**

Create `/tmp/prune_ingress.py` (scratch file, not committed):

```python
import re, sys

DROP = {"question-svc-ingress", "tags-ingress", "search-svc-ingress", "vote-svc-ingress"}
BANNER = "# ------------------------------------------------------------------------------"

path = sys.argv[1]
text = open(path, encoding="utf-8").read()
chunks = re.split(r"(?m)^---[ \t]*\n", text)

kept, carry = [], ""
for chunk in chunks:
    m = re.search(r"(?m)^  name: (\S+)\s*$", chunk)
    if m and m.group(1) in DROP:
        # The first document also holds the file header comment: preserve it for the next kept document.
        if not kept and not carry and BANNER in chunk:
            carry = chunk[: chunk.index(BANNER)]
        continue
    kept.append(carry + chunk)
    carry = ""

out = "---\n".join(kept)
# staging header lists the removed routes
for gone in ("/api/questions/*", "/api/tags/*", "/api/search/*", "/api/votes/*"):
    out = re.sub(r"(?m)^#   " + re.escape(gone) + r".*\n", "", out)
open(path, "w", encoding="utf-8").write(out)
```

Run:
```bash
python3 /tmp/prune_ingress.py k8s/overlays/staging/ingress.yaml
python3 /tmp/prune_ingress.py k8s/overlays/production/ingress.yaml
grep -n "^  name:" k8s/overlays/staging/ingress.yaml k8s/overlays/production/ingress.yaml
```
Expected remaining names in each file, in order: `stats-svc-ingress`, `chat-svc-ingress`, `profile-svc-ingress`, `estimation-svc-ingress`, `notification-svc-ingress`, `webapp-auth-ingress`, `overflow-webapp-ingress`. Confirm the header comment block is still the first thing in each file (`head -3`).

- [ ] **Step 5: Stale comments**

- `k8s/base/profile-svc/kustomization.yaml`: delete the line `# - Reputation points tracking`; change `# - RabbitMQ for receiving reputation events (VoteCasted, AnswerAccepted)` to `# - RabbitMQ for receiving UserDeleted events`.
- `k8s/base/stats-svc/deployment.yaml` line 5 and `kustomization.yaml` header: replace `Tracks question views, answer counts, user activity metrics` with `Chat usage statistics (Marten projections)`; fix any other Q&A wording found by `grep -n -i "question\|answer\|tag\|reputation\|vote" k8s/base/stats-svc/*.yaml k8s/base/profile-svc/*.yaml`.

- [ ] **Step 6: Verify**

```bash
kubectl kustomize k8s/overlays/staging > /tmp/staging-after.yaml && kubectl kustomize k8s/overlays/production > /tmp/production-after.yaml
grep -ciE "question|search-svc|vote|data-seeder|typesense" /tmp/staging-after.yaml /tmp/production-after.yaml
grep -E "^  name: .*-svc$|^  name: overflow-webapp$" /tmp/staging-after.yaml | sort -u
```
Expected: first grep `0` for both files; the Deployment/Service names are exactly `chat-svc estimation-svc notification-svc overflow-webapp profile-svc stats-svc`. `grep -c "^kind:" /tmp/*-after.yaml` is lower than the baseline by 4 Deployments + 3 Services + 4 Ingresses = 11 objects per overlay.
`grep -rn -i "question-svc\|search-svc\|vote-svc\|data-seeder" k8s/base k8s/overlays` -> no output.

- [ ] **Step 7: Commit**

```bash
git add -A k8s/base k8s/overlays
git commit -m "chore(k8s): remove question, search, vote and data-seeder manifests"
```

---

### Task 17: k8s reset scripts (Sonnet)

Four operator scripts list the removed databases/services and a Typesense step. Edit **text only**; nothing is executed.

**Files:** Modify `k8s/scripts/reset-staging.sh`, `k8s/scripts/reset-staging.ps1`, `k8s/scripts/reset-production.sh`, `k8s/scripts/reset-production.ps1`.

- [ ] **Step 1: In each of the four scripts**

- Header comment: `Drops and recreates all <env> databases + Typesense collection` -> `Drops and recreates all <env> databases`; the numbered step list: `5 PostgreSQL databases ... <env>_questions, <env>_profiles, <env>_votes, <env>_stats, <env>_estimations` -> `4 PostgreSQL databases: <env>_profiles, <env>_stats, <env>_chats, <env>_estimations`; delete the step `Drops & recreates the Typesense collection` and renumber the following steps; delete the `Note: Default tags are auto-seeded by QuestionService ...` comment lines; delete the `typesense.infra-production... reachable` prerequisite and the Typesense key variable from the prerequisites list and the usage example; in production scripts delete the phrase `so the DataSeeder can generate content` from the Ollama step description (the model pull itself stays: ChatService needs the model) and the `search index` / `The Typesense search index` list items in the confirmation banner and top comment.
- Variables: delete `TYPESENSE_HOST`, `TYPESENSE_PORT`, `TYPESENSE_COLLECTION`.
- `PG_DATABASES` array/list: remove `<env>_questions` and `<env>_votes`; **add** `<env>_chats` (it was never listed). Final order: profiles, stats, chats, estimations.
- `DEPLOYMENTS` array/list: remove `question-svc`, `search-svc`, `vote-svc`, `data-seeder-svc`; add `chat-svc` if absent. Final set: `profile-svc stats-svc chat-svc estimation-svc overflow-webapp notification-svc`.
- Delete the `require_env` / `Require-Env` call for the Typesense key and its `echo ... is set` line.
- Delete the entire "Drop & recreate Typesense collection" section (from its `# ====` banner through the end of its `fi` / closing brace) and the final summary line `Typesense : $TYPESENSE_COLLECTION`.
- Keep the RabbitMQ vhost cleanup step unchanged.

- [ ] **Step 2: Syntax-check without running**

Run: `bash -n k8s/scripts/reset-staging.sh && bash -n k8s/scripts/reset-production.sh && echo SH_OK` -> `SH_OK`.
PowerShell scripts: if `pwsh` exists, parse each `.ps1` with `[System.Management.Automation.Language.Parser]::ParseFile(...)` and expect 0 errors; otherwise state that the `.ps1` files were only read-reviewed.
Run: `grep -n -i "typesense\|question\|votes\|search-svc\|vote-svc\|seeder" k8s/scripts/*` -> no output.
Run: `grep -c "chats" k8s/scripts/reset-staging.sh k8s/scripts/reset-staging.ps1 k8s/scripts/reset-production.sh k8s/scripts/reset-production.ps1` -> at least 1 per file.

- [ ] **Step 3: Commit**

```bash
git add k8s/scripts
git commit -m "chore(k8s): update reset scripts for the chat architecture"
```

---

### Task 18: CI workflow and Dependabot (Haiku)

**Files:** Modify `.github/workflows/ci-cd.yml`, `.github/dependabot.yml`.

- [ ] **Step 1: `ci-cd.yml` (preserve indentation exactly)**

- In `build-images.strategy.matrix.include` delete the four 4-line entries for `QuestionService`, `SearchService`, `VoteService`, `DataSeederService` (each: `- service`, `dockerfile`, `image`, `context`).
- Delete the Terraform env line whose name is `TF_VAR_typesense_...` (it is the third `TF_VAR_*` line in the Terraform job `env:` block).
- In both deploy jobs (staging ~line 360-390, production ~line 480-505): delete the `kubectl rollout status deployment/<x>` lines for `question-svc`, `search-svc`, `vote-svc` (there is no `data-seeder-svc` rollout); delete the matching `echo "=== Logs from <x> ==="` + `kubectl logs ... -l app=<x>` pairs for those three. The existing file also contains duplicated `chat-svc`/`estimation-svc`/`notification-svc` log blocks in the staging "Deployment status" step; delete the **duplicate** second copy of those three pairs while you are there.
- In the "Smoke tests" step(s) delete the three `kubectl run curl-test ... http://question-svc|search-svc|vote-svc:8080/health` pairs (two lines each). Check whether both jobs have a smoke step and apply the same.
- Do not touch the `Cleanup old resources` step.

- [ ] **Step 2: `dependabot.yml`**

In the `docker` ecosystem `directories:` list delete `/Overflow.DataSeederService`, `/Overflow.QuestionService`, `/Overflow.SearchService`, `/Overflow.VoteService`; ensure `/Overflow.ChatService` is present (add it in alphabetical position if missing).

- [ ] **Step 3: Verify**

```bash
python3 -c "import yaml;[yaml.safe_load(open(f)) for f in ('.github/workflows/ci-cd.yml','.github/dependabot.yml')];print('YAML_OK')"
grep -n -i "question\|search-svc\|SearchService\|vote\|seeder\|typesense" .github/workflows/ci-cd.yml .github/dependabot.yml
```
Expected: `YAML_OK`, and the grep prints **nothing**. Then `grep -n "service:" .github/workflows/ci-cd.yml` lists exactly: ProfileService, StatsService, ChatService, EstimationService, NotificationService, WebApp.
`grep -c "rollout status" .github/workflows/ci-cd.yml` -> 12 (profile, stats, chat, estimation, notification, overflow-webapp in each of the two deploy jobs). Report the actual number.

- [ ] **Step 4: Commit**

```bash
git add .github
git commit -m "ci: remove Q&A services from image matrix, rollouts and smoke tests"
```

---

### Task 19: Terraform (Haiku)

`terraform apply` never drops a database it stops listing (the init script only creates). Removing the names therefore only stops (re)creating `*_questions` / `*_votes` and stops injecting their connection strings. Because the database list is a `null_resource` trigger, the next apply re-runs the idempotent create script once — harmless.

**Files:** Modify `terraform/data.tf`, `terraform/main.tf`, `terraform/outputs.tf`, `terraform/variables.tf`, `terraform/terraform.tfvars.example`.

- [ ] **Step 1: `data.tf`**

- Remove `question   = "staging_questions"` and `vote       = "staging_votes"` from `pg_staging_dbs`, and `question   = "production_questions"` / `vote       = "production_votes"` from `pg_production_dbs` (4 keys remain in each: profile, stats, estimation, chat).
- Delete the whole `# ---------- Typesense (shared, single instance) ----------` block (the three `typesense_*` locals).
- Header comments: delete the `typesense_url = "http://typesense...:8108"` line in the example output list (line ~10), change `Overflow owns its own databases / vhosts / Typesense collections inside them.` -> `Overflow owns its own databases / vhosts inside them.`, delete the `Typesense   → collection prefix ...` naming line.

- [ ] **Step 2: `main.tf`**

- Header comment: `PostgreSQL    → 10 databases (staging + production × 5 services)` -> `PostgreSQL    → 8 databases (staging + production × 4 services)`; the line listing credentials `(pg_password, rabbit_password, typesense_...)` -> `(pg_password, rabbit_password)`.
- Both ConfigMaps: delete the `CONNECTION_STRINGS__QUESTION_DB` and `CONNECTION_STRINGS__VOTE_DB` lines, and the whole `# --- Typesense ---` group (3 keys: `TYPESENSE_OPTIONS__CONNECTION_URL`, `__API_KEY`, `__COLLECTION_NAME`). In the staging map the `KEYCLOAK_OPTIONS__*` keys follow the Typesense group directly; keep them and add a blank line plus the comment `# --- Keycloak ---` before the first one for readability. Update the explanatory comment example `CONNECTION_STRINGS__QUESTION_DB  → ...ConnectionStrings:QuestionDb` to use `CONNECTION_STRINGS__CHAT_DB  → IConfiguration["CONNECTION_STRINGS:CHAT_DB"]` / `ConnectionStrings:ChatDb`.

- [ ] **Step 3: `outputs.tf`, `variables.tf`, `terraform.tfvars.example`**

- `outputs.tf`: delete both `typesense_url  = local.typesense_url` lines.
- `variables.tf`: delete the `# ====... TYPESENSE ... ====` banner and the `variable "typesense_..." { ... }` block.
- `terraform.tfvars.example`: delete the two comment lines about the Typesense key and the blank line before them.

- [ ] **Step 4: Verify**

```bash
cd terraform && terraform fmt -check -recursive && echo FMT_OK
terraform init -backend=false -input=false >/dev/null 2>&1 && terraform validate
grep -n -i "typesense\|question\|vote" *.tf terraform.tfvars.example
```
Expected: `FMT_OK`; `terraform validate` -> `Success! The configuration is valid.` (if `init` cannot download providers offline, report "validate not run: no provider access" — `fmt` still must pass); the grep prints nothing. Do **not** run `terraform plan` or `apply` (needs remote state credentials). `git status --short terraform` must show only the files above (`.terraform/` is git-ignored; if `.terraform.lock.hcl` changed, `git checkout -- terraform/.terraform.lock.hcl`).

- [ ] **Step 5: Commit**

```bash
cd .. && git add terraform
git commit -m "chore(terraform): remove question/vote databases and Typesense config"
```

---

## Part D — Docs

### Task 20: Rewrite `CLAUDE.md` (Haiku)

**Files:** Modify `CLAUDE.md` (replace the whole file).

- [ ] **Step 1: Write the new file**

Replace `/Users/vmelnichenko/personal/overflow-phase4/CLAUDE.md` with exactly:

````markdown
# Overflow

Private, ChatGPT-like LLM chat (Ollama-backed) plus Planning Poker, intentionally over-engineered as .NET microservices + a Next.js webapp. (It used to be a Stack Overflow–style Q&A platform; that was removed in the chat rework — see `docs/superpowers/specs/2026-12-09-chat-rework-design.md`.)

## Architecture

`webapp` → YARP gateway (`:8001` local, NGINX in k8s) → services:

| Route | Service | Storage / notes |
|---|---|---|
| `/chats/*` | ChatService | EF Core + Postgres (`chatDb`), Wolverine durable outbox, Redis (rate limits, generation lock), `IChatClient` (Microsoft.Extensions.AI + OllamaSharp); SSE streaming; **full accounts only** (anonymous-email users get 403) |
| `/profiles/*` | ProfileService | EF Core + Postgres; **source of truth for displayName + avatar** |
| `/stats/*` | StatsService | Marten event-sourcing (chat usage stats); Keycloak auth: `/stats/chat/public` anonymous, `/stats/me` authenticated, `/stats/admin/*` admin role |
| `/estimation/*` | EstimationService | EF Core + Postgres + Redis + WebSockets; **no Wolverine/RabbitMQ** |
| `/notifications/*` | NotificationService | RabbitMQ + FluentEmail.Mailgun (password reset, verify email, welcome) |

Inter-service messaging: RabbitMQ via **Wolverine** (durable outbox). Contracts are plain `record` types in `Overflow.Contracts` (`ChatTopicCreated`, `ChatTopicDeleted`, `ChatMessageCompleted`, `ChatMessageRated`, `UserDeleted`, `SendNotification`, `AdminUserUpdated`). Shared libs: `Overflow.Common` (secrets, auth, Wolverine/RabbitMQ, migrations), `Overflow.ServiceDefaults` (OTel, health, discovery).

## Local dev

```bash
cd Overflow.AppHost && dotnet run   # all backend (Postgres, RabbitMQ, Redis, Ollama, Keycloak, YARP)
cd webapp && npm install && npm run dev   # frontend
```
Aspire dashboard `:18888`, app `:3000`. `webapp/.env.development` is committed and works out of the box — don't edit it for normal dev. Chat needs a model in the AppHost `ollama` container: pull the `ChatModels:Default` model once (default `qwen3.5:4b`), e.g. `docker exec <ollama-container> ollama pull qwen3.5:4b`.

## Hard rules

- Package versions live in `Directory.Packages.props` only — never put `Version=` in a `.csproj`.
- Never hardcode hex colors in the webapp — use semantic tokens (see Styling). `npm run lint:design` (CI) enforces this.
- Chat message content (user and assistant) is **markdown, not HTML**: render it with `react-markdown` **without** `rehype-raw`, never via `dangerouslySetInnerHTML`. If user-authored HTML is ever reintroduced it must be sanitized server-side (HtmlSanitizer) before persisting.
- Don't modify `webapp/.env.development`.

## Backend (services + CQRS)

- Every `Program.cs` starts with `AddEnvVariablesAndConfigureSecrets()` + `AddServiceDefaults()`; every service calls `ConfigureKeycloakFromSettings()` + `AddKeyCloakAuthentication()` (Chat, Profile, Stats, Estimation, Notification). Anonymous endpoints are opted in per action with `[AllowAnonymous]` (e.g. `/stats/chat/public`); chat endpoints additionally reject anonymous-email users.
- **CQRS via [CommandFlow](https://www.nuget.org/packages/CommandFlow)**: register with `AddCommandFlow(typeof(Program).Assembly)`. Handlers in `Features/<Entity>/Commands/` and `Features/<Entity>/Queries/`; commands/queries are `record`s implementing `ICommand<T>`/`IQuery<T>`. Controllers only delegate to `ISender`. Business failures use `CSharpFunctionalExtensions.Result<T>` (no exceptions).
- **ChatService**: topics/messages CRUD in `Features/Topics` and `Features/Messages`; streaming lives in `Features/Messages/Generation/GenerationRunner` (SSE via `Http/SseResults`, persists + publishes `ChatMessageCompleted` through the outbox in one transaction); `Llm/` holds the model registry (`ChatModels`/`ChatProviders` config; Ollama runs with `Think=false`), context trimming and the auto-title prompt. One active generation per user (Redis lock) plus per-minute/per-day quotas.
- **Wolverine** uses `UseConventionalRouting()` — `bus.PublishAsync(...)` auto-routes, no registration; listener queues are named `{MessageFullName}.{ApplicationName}`. ChatService publishes through its transactional publisher (durable outbox). Handlers (any class with `Handle`/`HandleAsync`) live in `<Service>/MessageHandlers/`, auto-discovered.
- Pagination: `PaginationResult<T>`/`PaginationRequest` from `Overflow.Common`, max page size 50 (ChatService topic list uses cursor pagination).
- **Adding a service**: wire the two `Program.cs` calls above, register it in `Overflow.AppHost/AppHost.cs` (`.WithReference(...)` + YARP route), reference the 3 shared libs, add a `k8s/base/<svc>` dir + overlay entries + ingress rule + CI image matrix entry.
- **EF migrations**: `dotnet ef migrations add <Name> --project Overflow.<Service> --context <Service>DbContext` (from repo root). They auto-run at startup via `app.MigrateDbContextAsync<...>()`.
- **Event flows + admin panel** (fire-and-forget: admin endpoints publish `UserDeleted` to RabbitMQ, return 202; the `UserDeletedHandler`s in ProfileService, ChatService and StatsService do cleanup): see `Overflow.Contracts/` and each service's `MessageHandlers/`.

## Webapp (Next.js 16, App Router)

React 19, TypeScript, Tailwind 4, HeroUI, react-hook-form + zod, zustand, react-markdown, Recharts, next-auth v5.

- **Server Actions** (`src/lib/actions/`, one file per domain: chat, stats, profile, admin, estimation, auth) are the primary data layer; all backend calls go through **`fetchClient<T>()`** — prepends `API_URL`, attaches the session JWT, returns `{data, error}` (never throws), calls `notFound()` on 404.
- **Chat** (`src/app/(main)/chat/**`, `src/components/chat/`, `src/lib/chat/`): token streaming is SSE proxied by route handlers `src/app/api/chat/[topicId]/stream` and `.../regenerate/[userMessageId]` (they attach the session JWT and forward the abort signal); client state in `useChatStream` + zustand `useChatStore`; zod schemas for requests and SSE events in `src/lib/schemas/chat.ts`. Chat statistics: `stats-actions.ts` + `src/lib/schemas/chat-stats.ts`; profile page shows personal stats, `/admin/stats` the admin dashboard, `RightSidebar` the "Popular models" widget (profile pages only — see `src/lib/layout.ts`).
- Zod schemas in `src/lib/schemas/`. Zustand stores + hooks in `src/lib/hooks/`. WebSocket (planning poker) is read-only push via `useRoomWebSocket.ts`; mutations go through server actions.
- Route groups: `(auth)` = bare layout, `(main)` = `LayoutShell`. `proxy.ts` redirects unauthed users off protected routes (`/chat*`, `/admin/*`, `/session`) to `/auth-gate`; guests (anonymous accounts) on `/chat*` are redirected to their profile page to upgrade. `next.config.ts` 301-redirects the removed `/questions/*` URLs to `/chat`.
- **Styling**: HeroUI v3 (+ local wrappers in `src/components/ui/`, notably `Surface`) + Tailwind 4 token classes (`bg-accent`, `text-foreground`, …). Color tokens in `src/lib/theme/colors.ts` (generated to CSS vars by `src/lib/theme/css.ts`); dark/light via `next-themes`. Full guide in `webapp/STYLE.md`.

## Auth (Keycloak, `overflow` realm)

- Services validate Keycloak JWTs (`KeycloakOptions` in `appsettings.json`); user id via `User.FindFirstValue(ClaimTypes.NameIdentifier)`. Webapp uses NextAuth (`src/auth.ts`) — Keycloak SSO + Credentials providers.
- **Guests get real Keycloak accounts** (random creds, `anon_*@anonymous.overflow.local` email) so the backend has a single auth path; they are used for Planning Poker. Chat is for full accounts only. Flow: `createGuestAndSignIn()` → `POST /api/auth/anonymous` → sign in. Upgrade via `POST /api/auth/upgrade`. Helpers in `src/lib/keycloak-admin.ts` (`isAnonymousEmail`, `ANONYMOUS_EMAIL_DOMAIN`).
- Anonymous-user gotcha: Keycloak users need `emailVerified: true`, `requiredActions: []`, non-empty `lastName`, no custom attributes — else Direct Access Grant fails with "Account is not fully set up".

## Infra / CI / deploy

- Branches: `development` → staging (`apps-staging`), `main` → production (`apps-production`).
- CI (`.github/workflows/ci-cd.yml`): build → test (`dotnet test`, `npm test`, `lint:design`) → Docker images → GHCR → `kubectl apply -k k8s/overlays/<env>`. Manifests: `k8s/base/` (per service) + `k8s/overlays/{staging,production}/` (Kustomize). **`kubectl apply` does not prune**: deleting a service means also `kubectl delete`-ing its Deployment/Service/Ingress by hand.
- Chat streaming needs the NGINX ingress for `/api/chats` to keep `proxy-buffering: "off"` and `proxy-read-timeout`/`proxy-send-timeout` ≥ 300s (already set in the overlays).
- **Secrets**: dev = appsettings + env vars only. Staging/prod = Infisical at startup (`AddEnvVariablesAndConfigureSecrets()`), keys in `SCREAMING_SNAKE_CASE` with `__` → `:` (e.g. `CONNECTION_STRINGS__CHAT_DB`). Databases are created by Terraform (`terraform/`), never dropped by it.
````

- [ ] **Step 2: Verify the claims that are checkable**

```bash
grep -n -i "typesense\|question-svc\|vote\|reputation\|DataSeeder\|Search/Stats" CLAUDE.md
```
Expected: no output. Spot-check three statements against the code: `grep -n "AllowAnonymous" Overflow.StatsService/Controllers/ChatStatsController.cs` (one hit), `grep -n "proxy-read-timeout" k8s/overlays/staging/ingress.yaml` (chat ingress has 330), `ls webapp/src/app/api/chat/\[topicId\]` (`regenerate`, `stream`). If the ChatService bullet claims something the code contradicts (e.g. a renamed `Http/SseResults.cs`), fix the text, not the code.

- [ ] **Step 3: Commit**

```bash
git add CLAUDE.md
git commit -m "docs: rewrite CLAUDE.md for the chat architecture"
```

---

### Task 21: Root README and service READMEs (Haiku)

**Files:** Modify `README.md`, `Overflow.AppHost/README.md`, `Overflow.Common/README.md`, `Overflow.ProfileService/README.md`, `Overflow.StatsService/README.md`.

- [ ] **Step 1: `README.md`**

- Intro: `A Stack Overflow–style Q&A platform built as ...` -> `A private, ChatGPT-like LLM chat (Ollama-backed) plus Planning Poker, built as ...`.
- Architecture block: delete `/api/questions, /api/tags`, `/api/search`, `/api/votes` lines; add `/api/chats  → chat-svc  (PostgreSQL, Redis, Ollama, SSE)`; delete the bullet about `data-seeder-svc`.
- Tech stack Data row: `PostgreSQL (one database per service), Redis, Typesense` -> `PostgreSQL (one database per service), Redis, Ollama`.
- Quick start comment: `Postgres, RabbitMQ, Redis, Typesense, Keycloak, YARP gateway` -> `Postgres, RabbitMQ, Redis, Ollama, Keycloak, YARP gateway`.
- Services table: remove QuestionService, SearchService, VoteService, DataSeederService rows; add `| [ChatService](Overflow.ChatService/) | Topics, messages, SSE streaming, model registry | [README](Overflow.ChatService/README.md) |`; ProfileService -> `User profiles`; StatsService -> `Chat usage statistics (Marten projections)`.
- Event Flow block, replace with (first verify publishers with `grep -rn "PublishAsync(new UserDeleted\|PublishAsync(new SendNotification" Overflow.* --include=*.cs | grep -v /obj/` and correct the first two lines to match reality):
```
chat-svc          → ChatTopicCreated / ChatTopicDeleted / ChatMessageCompleted / ChatMessageRated
profile-svc       → UserDeleted

stats-svc         ← ChatTopicCreated / ChatTopicDeleted / ChatMessageCompleted / ChatMessageRated, UserDeleted
chat-svc          ← ChatMessageCompleted (auto-title), UserDeleted
profile-svc       ← UserDeleted
notification-svc  ← SendNotification
```

- [ ] **Step 2: Service READMEs**

- `Overflow.AppHost/README.md`: remove the Typesense row (line ~24) and the SearchService/QuestionService/VoteService/DataSeeder rows (line ~32 area); add Ollama and ChatService rows if missing; fix any port/dependency table accordingly. `grep -n -i "typesense\|question\|vote\|search\|seeder" Overflow.AppHost/README.md` afterwards -> no output.
- `Overflow.Common/README.md`: delete `AddTypesenseHealthCheck()` from the `HealthCheckExtensions` row and the `TypesenseHealthCheck` row.
- `Overflow.ProfileService/README.md`: line 3 `User profiles and reputation tracking` -> `User profiles`; delete the `UserReputationChanged` row in the events table and the `UserReputationChangedHandler.cs` line in the file tree; rewrite the "Possible improvements" bullets that mention reputation (caching on reputation change; activity log from `QuestionCreated`/`AnswerCountUpdated`) to refer to profile edits / `UserDeleted`, or delete them; if the README documents `sortBy=reputation`, remove it.
- `Overflow.StatsService/README.md`: replace the `## Endpoints` table with the real chat endpoints (`GET /stats/chat/public` anonymous, `GET /stats/me` authenticated, `GET /stats/admin/overview` and `/stats/admin/models` admin) — values from `Controllers/ChatStatsController.cs`; delete the `## Events Consumed` Q&A table, the `## Marten Projections` section (TrendingTags/TopUsers), the file-tree lines for the deleted model/projection/controller files and the possible-improvement bullets about trending tags / `QuestionDeletedHandler` / top-users caching; keep the `## Chat statistics` section.

- [ ] **Step 3: Verify**

`grep -n -i "typesense\|reputation\|question\|vote\|search\|seeder\|trending\|top.users" README.md Overflow.AppHost/README.md Overflow.Common/README.md Overflow.ProfileService/README.md Overflow.StatsService/README.md Overflow.Contracts/README.md` -> no output except harmless generic English words (e.g. "search" in the chat topic search); list any remaining hit and justify or fix it.

- [ ] **Step 4: Commit**

```bash
git add README.md Overflow.AppHost/README.md Overflow.Common/README.md Overflow.ProfileService/README.md Overflow.StatsService/README.md
git commit -m "docs: update README files for the chat architecture"
```

---

### Task 22: `docs/`, k8s and terraform READMEs, Postman (Haiku)

**Files:** Modify `docs/INFISICAL_SETUP.md`, `docs/INFRASTRUCTURE.md`, `docs/NETWORK_ARCHITECTURE.md`, `docs/QUICKSTART.md`, `docs/KEYCLOAK_SETUP.md`, `docs/PENDING_MAJOR_UPGRADES.md`, `docs/keycloak/overflow-local-realm.json` (description string only), `docs/keycloak/overflow-staging-realm.json` (only if it contains the same string), `docs/postman/overflow-api.postman_collection.json`, `k8s/README.md`, `terraform/README.md`.

- [ ] **Step 1: Markdown docs (edit per file; criterion = the grep in Step 3)**

- `docs/INFISICAL_SETUP.md`: delete rows for the Typesense key secret, `CONNECTION_STRINGS__QUESTION_DB`, `CONNECTION_STRINGS__VOTE_DB`, `TYPESENSE_OPTIONS__*` (search-svc row); in the `/app/services` folder description drop `Typesense`; in the `/infra` row and the CI secret list drop the Typesense secret; add a note under the AI-user secrets: `AI_ANSWER_*` secrets are no longer read by any service (DataSeederService was removed); they may be deleted by an operator. Fix any "N secrets" count in text only if you can recount from the table; otherwise reword to "all secrets".
- `docs/INFRASTRUCTURE.md`: remove Typesense from the shared-infrastructure lists (lines ~10, 16, 73); delete the replica-table rows `question-svc`, `search-svc`, `vote-svc` (and `data-seeder-svc` if present); drop the Typesense variable from the variables list; change database-backup text to `<env>_profiles`, `_stats`, `_chats`, `_estimations` and the `for db in ...` loop to `profiles stats chats estimations`; replace the example service `question-svc` in the `kubectl` examples with `chat-svc`.
- `docs/NETWORK_ARCHITECTURE.md`: delete the four route rows `/api/questions|tags|search|votes`; add `/api/chats/*` -> `/chats/*` -> `chat-svc:8080` if absent; example DNS `question-svc.apps-staging...` -> `chat-svc.apps-staging...`; database list -> `staging_profiles`, `staging_stats`, `staging_chats`, `staging_estimations`; delete the Typesense row and the `TYPESENSE_OPTIONS__CONNECTION_URL` row; env var row -> `CONNECTION_STRINGS__PROFILE_DB`, `…STAT_DB`, `…CHAT_DB`, `…ESTIMATION_DB`.
- `docs/QUICKSTART.md`: delete `Typesense` from the lines at ~10, 27, 47, 59 (and the Typesense secret/variable names); `question-svc` examples -> `chat-svc`.
- `docs/KEYCLOAK_SETUP.md` (line ~126): the sentence about `ai-assistant@overflow.local` — keep the user in the list but remove the requirement that it match the DataSeeder AI options; say the user is a leftover seed account no longer used by any service.
- `docs/PENDING_MAJOR_UPGRADES.md` line ~33: smoke-tested list `Stats, Question, Profile, Vote, Estimation` -> `Stats, Profile, Estimation, Chat` and append `(Question/Vote services were removed in the chat rework)`.
- `docs/keycloak/overflow-local-realm.json` line ~211: description `...used by the webapp signup route and DataSeederService to create/manage users...` -> `...used by the webapp signup route to create/manage users via Keycloak Admin API`. Run `grep -n DataSeeder docs/keycloak/*.json` first and edit **only** the description text of each match; then `python3 -c "import json,glob;[json.load(open(f)) for f in glob.glob('docs/keycloak/*.json')]"` must print nothing.
- `k8s/README.md`: update the directory tree (delete `question-svc/`, `search-svc/`, `vote-svc/`, `data-seeder-svc/` lines; add `chat-svc/` if missing), the "5 PostgreSQL databases" bullets (-> 4: profiles, stats, chats, estimations), delete the Typesense bullets and the Typesense key `export` lines, delete the `Pulls the Ollama model ... DataSeeder` wording (keep the model pull; say ChatService needs it), delete the checklist lines for the four services, and replace `question-svc`/`search-svc` in `kubectl` examples with `chat-svc`/`stats-svc`. Add a short subsection "Removing a service" stating that `kubectl apply -k` does not prune and giving the command pattern `kubectl delete deployment,service,ingress <name> -n <ns>`.
- `terraform/README.md`: delete the three `TYPESENSE_OPTIONS__*` rows, every mention of the Typesense variable/secret (lines ~111, 161, 171, 182), `typesense` from the infra diagram list and prerequisite line.

- [ ] **Step 2: Postman collection (script)**

Create `/tmp/prune_postman.py` (scratch, not committed):

```python
import json

path = "docs/postman/overflow-api.postman_collection.json"
raw = open(path, encoding="utf-8").read()
data = json.loads(raw)

DROP_FOLDERS = {"Questions", "Tags", "Search", "Votes"}
DROP_URL_PARTS = ("trending-tags", "top-users")

def url_text(item):
    req = item.get("request", {})
    url = req.get("url", "")
    return url if isinstance(url, str) else url.get("raw", "")

def prune(items):
    out = []
    for it in items:
        if "item" in it:
            if it["name"] in DROP_FOLDERS:
                continue
            it["item"] = prune(it["item"])
            if not it["item"]:
                continue
        elif any(p in url_text(it) for p in DROP_URL_PARTS):
            continue
        out.append(it)
    return out

data["item"] = prune(data["item"])
indent = 2 if raw.startswith('{\n  "') else 4
open(path, "w", encoding="utf-8").write(json.dumps(data, indent=indent, ensure_ascii=False) + "\n")
```
Run `python3 /tmp/prune_postman.py` from the repo root, then `git diff --stat docs/postman`. Expected: a deletions-dominated diff. If the diff shows large whitespace-only churn (indent detection wrong), `git checkout docs/postman`, switch `indent` to the other value and re-run. Then `python3 -c "import json;d=json.load(open('docs/postman/overflow-api.postman_collection.json'));print([i['name'] for i in d['item']])"` -> `['Auth', 'Profiles', 'Planning Poker', 'Notifications']` (the Stats folder only held the two Q&A endpoints and is dropped by the rule above; if it held other requests it stays — report).

- [ ] **Step 3: Verify**

```bash
grep -rn -i "typesense\|question-svc\|search-svc\|vote-svc\|data-seeder\|DataSeeder\|reputation\|_questions\|_votes\|/api/questions\|/api/votes\|/api/search" docs k8s/README.md terraform/README.md | grep -v "^docs/superpowers/"
```
Expected: no output (a leftover in a historical sentence you chose to keep must be listed in your report with a reason).

- [ ] **Step 4: Commit**

```bash
git add docs k8s/README.md terraform/README.md
git commit -m "docs: remove Q&A, Typesense and reputation from infra docs and Postman collection"
```

---

## Part E — Verification

### Task 23: Full verification and leftover grep (Haiku)

- [ ] **Step 1: Backend**

Run: `dotnet build Overflow.slnx --configuration Release 2>&1 | tail -4` -> `Build succeeded.` `0 Error(s)`.
Run: `dotnet test Overflow.slnx --no-build --configuration Release 2>&1 | grep -E "Passed!|Failed!|Skipped"` -> every project `Passed!`, no `Failed!`. Paste per-project totals. Expected totals: UnitTests = 25 minus the tests removed in Task 12 (report the actual), StatsService.Tests 60, ChatService.Tests 76. State explicitly how many Docker-gated tests were **skipped** (0 if Docker is up; otherwise an environment blocker, not a pass).

- [ ] **Step 2: Webapp**

Run from `webapp/`: `npm test 2>&1 | tail -6` (all pass; expected count 117 + 5 layout + 2 redirect - 2 removed lint-design tests = **122**, report the actual), `npx tsc --noEmit` (no output), `npm run lint:design 2>&1 | tail -2` (`design-system lint passed`), `npm run lint 2>&1 | tail -8` (no new errors; report pre-existing ones separately), `npm run build 2>&1 | tail -15` — if the build needs env/Infisical unavailable locally, report it as a blocker instead of editing env files.

- [ ] **Step 3: Leftover grep (code, config, docs; excluding plans/specs and EF migrations)**

```bash
cd /Users/vmelnichenko/personal/overflow-phase4
git grep -n -i -E "QuestionService|SearchService|VoteService|DataSeeder|typesense|question-svc|vote-svc|search-svc|data-seeder|UserReputationChanged|ReputationHelper|ReputationReason|VoteCasted|HtmlSanitizer|TrendingTag|TopUsers|TagDailyUsage|UserDailyReputation|fetchProfileMap|useTagStore|question-actions|tag-actions" -- . ':!docs/superpowers' ':!**/Migrations/**'
```
Expected: **no output** (CLAUDE.md legitimately says `HtmlSanitizer` once; if that is the only hit, accept it and say so).
Also: `git grep -n -i "reputation" -- . ':!docs/superpowers' ':!**/Migrations/**'` -> no output.
Also: `git grep -n "/questions" -- webapp ':!webapp/package-lock.json'` -> only `next.config.ts`, `legacy-redirects.test.ts`, `layout.test.ts`.
Also: `git status --short | head` -> clean; `git log --oneline -30` shows one commit per task.

- [ ] **Step 4: Manifest and YAML sanity**

`kubectl kustomize k8s/overlays/staging >/dev/null && kubectl kustomize k8s/overlays/production >/dev/null && echo KUSTOMIZE_OK` -> `KUSTOMIZE_OK`.
`cd terraform && terraform fmt -check -recursive && echo FMT_OK`.

- [ ] **Step 5: Report**

Paste real outputs of Steps 1–4 and every blocker. No commit.

---

### Task 24: Final review (Sonnet)

- [ ] **Step 1:** Review `git diff 83b33dd...HEAD` (the docs-branch commit this worktree started from; use `origin/development...HEAD` if a remote is available) for: anything removed that is still referenced (build + tsc already prove code; check YAML/CI/docs by reading), accidental deletions of kept items (`AppPagination`, `PopularModels`, `NotificationService`, `AdminUserUpdated`, `@tailwindcss/typography`), a correct `RemoveReputation` migration (Up drops, Down restores), the redirect being 301, no hex colours added, no secrets committed, commit messages without AI trailers. Report findings; fix only clear defects.

---

## Phase 4 done when

- [ ] `dotnet build Overflow.slnx --configuration Release` succeeds with 0 errors, `dotnet test` shows 0 failures (skipped Docker-gated tests, if any, are reported as blockers).
- [ ] `cd webapp && npm test`, `npx tsc --noEmit`, `npm run lint:design` are green; `npm run build` result reported.
- [ ] `Overflow.Question/Vote/Search/DataSeederService` directories, their k8s base dirs, CI matrix entries, Dependabot entries, AppHost registrations, YARP routes (`/questions`, `/tags`, `/search`, `/votes`) and solution entries are gone (Task 23 leftover grep returns nothing).
- [ ] `GET /questions/anything` on the webapp answers **301** with `Location: /chat` (unit test + curl verified).
- [ ] No `reputation` anywhere in code, DTOs, session types or docs; migration `RemoveReputation` exists.
- [ ] `kubectl kustomize` renders both overlays with exactly the services `chat, estimation, notification, profile, stats, webapp`; `terraform fmt -check` passes (and `validate` if providers were reachable).
- [ ] `CLAUDE.md` describes the chat architecture (route table, auth statement, markdown rule, SSE ingress note) and no longer says "Search/Stats skip auth"; READMEs and `docs/` are consistent.
- [ ] Right-sidebar rule re-decided (`showRightSidebar`, tested); Phase 3 notes resolved.
- [ ] The **Operator follow-up** section was handed to the human owner; nothing in it was executed by any task.

---

## Operator follow-up — NOT automated, NOT part of any task

These are irreversible or production-affecting. A human runs them deliberately, after the Phase 4 release has been deployed (staging first). Back up before dropping. None of these commands has been run or verified against a live system by this plan.

**0. Order of operations for a release.** (a) Merge `feature/chat-phase-4-qa-removal` to `development`; CI deploys staging; verify chat, profile, stats, poker, login and that `/questions/x` -> 301 `/chat`. (b) Do items 1–6 on **staging**. (c) After the `development -> main` release, repeat on **production**. `kubectl apply -k` never prunes, so until step 1 the old Deployments keep running against databases/queues that no longer receive traffic.

**1. Delete the orphaned k8s objects** (per namespace `apps-staging` / `apps-production`):
```bash
for ns in apps-staging apps-production; do
  kubectl delete deployment question-svc search-svc vote-svc data-seeder-svc -n $ns --ignore-not-found
  kubectl delete service question-svc search-svc vote-svc -n $ns --ignore-not-found
  kubectl delete ingress question-svc-ingress tags-ingress search-svc-ingress vote-svc-ingress -n $ns --ignore-not-found
done
```
Check what exists first with `kubectl get deploy,svc,ingress -n <ns>`; the `overflow-infra-config` ConfigMap is rewritten by `terraform apply` (stale keys disappear then).

**2. RabbitMQ leftovers (do this promptly — one of them grows unbounded).** The vhosts are `overflow-staging` / `overflow-production`. Wolverine named listener queues `{MessageFullName}.{ApplicationName}` and exchanges by message full name. After the removal, these queues have no consumer:
- Still receiving traffic (bound to the live `UserDeleted` exchange) -> **delete immediately**: `Overflow.Contracts.UserDeleted.Overflow.QuestionService`, `Overflow.Contracts.UserDeleted.Overflow.VoteService`.
- Dead-ended (publishers are gone, may hold old messages): `Overflow.Contracts.QuestionCreated.Overflow.SearchService`, `...QuestionCreated.Overflow.StatsService`, `...QuestionCreated.Overflow.DataSeederService`, `...QuestionUpdated.Overflow.SearchService`, `...QuestionDeleted.Overflow.SearchService`, `...AnswerCountUpdated.Overflow.SearchService`, `...AnswerAccepted.Overflow.SearchService`, `...VoteCasted.Overflow.QuestionService`, `...UserReputationChanged.Overflow.ProfileService`, `...UserReputationChanged.Overflow.StatsService`.
- Exchanges (optional tidy): `Overflow.Contracts.QuestionCreated|QuestionUpdated|QuestionDeleted|AnswerCountUpdated|AnswerAccepted|VoteCasted|UserReputationChanged`.
Verify the real names first: `rabbitmqadmin -V <vhost> list queues name messages consumers` and delete only queues of removed services (consumers = 0), e.g. `rabbitmqadmin -V <vhost> delete queue name=<queue>` or `DELETE /api/queues/<vhost>/<queue>` on the management API. Also look for dead-letter queues of those services. (Alternative: the existing `k8s/scripts/reset-<env>.sh` wipes the whole vhost — but it also drops **all** databases, so it is a full reset, not a cleanup.)

**3. Drop the removed databases** (data loss accepted by spec D8; take a `pg_dump` first if there is any doubt): `staging_questions`, `staging_votes`, `production_questions`, `production_votes` on the shared Postgres in `infra-production`. Export the Postgres admin credential into your own shell session first (never paste it into a file or into this repo), then:
```bash
kubectl exec -n infra-production <postgres-pod> -- pg_dump -U postgres -Fc staging_questions > staging_questions.dump   # backup; keep it outside the repo
kubectl exec -n infra-production <postgres-pod> -- psql -U postgres -c 'DROP DATABASE "staging_questions"'
```
(If the pod requires the credential, pass it through the pod's own environment or `kubectl exec ... env`, not on the command line you commit.) Terraform never drops these databases; leaving them costs only disk.

**4. StatsService (`staging_stats` / `production_stats`) Marten leftovers.** Code no longer registers the Q&A event types or documents; old rows are inert but wasteful, and old `UserReputationChanged` events sit in per-user streams. After a backup, inspect then clean:
```sql
SELECT DISTINCT type FROM mt_events;                       -- expect question_created, user_reputation_changed + chat_* types
DELETE FROM mt_events WHERE type IN ('question_created','user_reputation_changed');
DELETE FROM mt_streams s WHERE NOT EXISTS (SELECT 1 FROM mt_events e WHERE e.stream_id = s.id);
DROP TABLE IF EXISTS mt_doc_tagdailyusage, mt_doc_userdailyreputation;
```
Confirm table and type names with `\dt mt_doc_*` / the `SELECT DISTINCT` above before running; do not run on a guess.

**5. Typesense.** Delete the collections `staging_questions` / `production_questions` (the code that used them is gone) on the shared server — which belongs to the separate `infrastructure-helios` repo; whether to keep that server for other projects is that repo's decision. In GitHub Actions secrets and Infisical remove the Typesense key secrets (`TYPESENSE_*`), `CONNECTION_STRINGS__QUESTION_DB`, `CONNECTION_STRINGS__VOTE_DB` and the `AI_ANSWER_*` / AI-user secrets if present. Do this only after the release no longer needs a rollback path (a rollback to the previous image set would need them).

**6. Keycloak / profile data.** The `ai-assistant` user (created by the removed DataSeeder bootstrap) still exists in Keycloak and as a ProfileService row on staging/production. Delete it through the admin panel (publishes `UserDeleted`) if it is not wanted. The realm JSON seed in `docs/keycloak/` still contains `ai-assistant@overflow.local`; harmless for local dev.

**7. Pre-production checks from spec §7/§9 that no task can verify:** shared Ollama in `infra-production` can serve interactive load (`OLLAMA_NUM_PARALLEL`, CPU/GPU); NGINX ingress for `/api/chats` has `proxy-buffering: "off"` and read/send timeouts of 330 s in the **live** cluster (the manifests already do); the `RemoveReputation` migration ran on startup of `profile-svc` (check its logs).

---

## Risks

| Risk | Mitigation |
|---|---|
| Orphaned `UserDeleted` queues for Question/Vote services grow forever | Operator step 2 (explicit names). Called out first in the cutover order. |
| `kubectl apply -k` does not prune: removed services keep running and keep consuming from RabbitMQ / hitting dropped config | Operator step 1; CLAUDE.md states it. |
| `RemoveReputation` migration runs automatically at ProfileService startup and drops the column | Accepted by spec D8; `Down` restores the column with default 0; migration reviewed in Task 9 and Task 24. |
| Old `UserReputationChanged`/`QuestionCreated` events remain in Marten streams while their types are no longer registered | Inline chat projection only processes newly appended events; `ArchiveStream` does not deserialize; cleanup SQL in operator step 4. If a future rebuild of projections is ever run, clean the events first. |
| `next.config` redirect precedes `proxy.ts`: unauthenticated visitors to `/questions/ask` get `/chat` then `/auth-gate` (callbackUrl `/chat`) | Intended; no Q&A route remains to return to. |
| Cached 301s are sticky in browsers | Intended permanence per D9. |
| Haiku edits to large YAML/scripts (ingress, reset scripts, CI) | Ingress edited by script with exact expected names; every infra task has a render/parse verification (`kubectl kustomize`, `yaml.safe_load`, `bash -n`, `terraform fmt/validate`); reset scripts and review are Sonnet. |
| Removing packages in `Directory.Packages.props` breaks a project that relied on them transitively | Task 12/14 build after each removal; orphan check script. |
| `credentials-provider.ts` and `k8s/base/infisical/secret.yaml` were not readable while planning | Task 6 tells the implementer to open the file and delete one named line; `secret.yaml` is untouched by every task. |
| `npm run build` / dev-server checks may need Infisical or env not available locally | Reported as blockers rather than worked around (do not edit `.env.development`). |
| Right-sidebar decision (profiles only) changes layout for pages that no longer show a sidebar | Pure, tested rule; Phase 5 visual pass can revisit. |
