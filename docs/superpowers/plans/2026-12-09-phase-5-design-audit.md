# Phase 5 — Design Audit of Every Page + STYLE.md Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking. **Execution model (roadmap, mandatory):** orchestrator and every subagent run on Sonnet at most, never Opus; Haiku for mechanical tasks. Each task states its model. Reviews (spec + quality) run on Sonnet.

**Goal:** Close the design-system loop from spec §6 (6d visual pass, 6e STYLE.md) on the surviving pages after Q&A removal: fix input fills on the grey canvas, enforce text-contrast rules, make hover/pressed shadows consistent, extend `lint:design` where cheap, and bring STYLE.md in line with reality.

**Architecture:** Contrast and fill rules become *tested token facts* (Vitest over `colors.ts`/`css.ts`) so they cannot regress silently; one narrowly scoped lint rule bans the two always-failing text tokens; everything regex-undetectable (text-on-canvas vs text-on-card) becomes a manual checklist that the browser-driven visual pass (Part B) walks page by page, in light + dark, desktop + 375 px.

**Tech Stack:** Next.js 16, Tailwind 4, HeroUI v3 (`@heroui/styles` CSS variables), Vitest, `webapp/scripts/lint-design.mjs`, built-in browser tools (`mcp__Claude_Browser__*`), .NET Aspire AppHost for the local backend.

**Worktree:** `/Users/vmelnichenko/personal/overflow-phase5`, branch `feature/chat-phase-5-design-audit` (Phases 0-4 merged). Never touch `/Users/vmelnichenko/personal/overflow` or the `overflow-phase0..4` worktrees. All commands below run from the worktree root unless a `cd` is shown. Commit messages: conventional style, **no AI trailers** (user rule).

**Spec/roadmap inputs:** `docs/superpowers/specs/2026-12-09-chat-rework-design.md` §6 (6a-6e) and §7; `docs/superpowers/plans/2026-12-09-chat-rework-roadmap.md`.

---

## Access prerequisites (state blockers before starting)

| Resource | Needed by | Notes |
|---|---|---|
| Docker | Part B | Aspire starts Postgres, Keycloak, RabbitMQ, Redis, Typesense, Ollama containers. If Docker is not running, Part B is blocked: report it and stop. |
| .NET SDK + `dotnet run` for `Overflow.AppHost` | Part B | |
| Built-in browser (`mcp__Claude_Browser__*`) | Part B | Read skill `anthropic-skills:built-in-browser` first. |
| Ollama model weights (multi-GB) | **not needed** | Chat *streaming* cannot be verified. Layout, empty states, sidebar, composer, error states can. |
| Jira / Confluence / Nexus / Azure | none | |

## Facts about the current code (verified; do not re-derive)

- Surviving routes: `(main)`: `/`, `/planning-poker`, `/planning-poker/new`, `/planning-poker/[roomId]`, `/profiles/[id]`, `/admin` (index), `/admin/users`, `/admin/stats`, `/auth-gate`, `/chat`, `/chat/[topicId]`; `(auth)`: `/login`, `/signup`, `/forgot-password`, `/reset-password`, `/verify-email`; root: `not-found.tsx`, `error.tsx`, `loading.tsx`. (`/admin` index page exists: include it in the pass.)
- Light ladder (`webapp/src/lib/theme/colors.ts`): canvas `background` = zinc-100 `#f4f4f5`; `content1` (chrome) = zinc-50; `content2` (card) = `#ffffff`; `content3` (interactive/sunken) = zinc-200 `#e4e4e7`; `content4` = zinc-300. Dark: `#000000` / `#18181b` / `#27272a` / `#3f3f46` / `#52525b`. Foreground scale is inverted in dark but shade numbers still increase with contrast in both themes.
- **Leftover 1 root cause:** `css.ts` emits `--field-background: default-100`. Light: default-100 = zinc-100 = canvas, so a HeroUI input placed directly on the canvas has no visible fill. Dark: default-100 = zinc-800 = `#27272a` = `content2`, so inputs inside dark cards have no fill either. Inputs live in `src/components/ui/Field.tsx` (`TextInput`, `TextAreaField`) and `src/components/ui/SelectField.tsx`; 18 files use them (list in Task 2).
- **Leftover 2:** `SECTION_LABEL` in `planning-poker/[roomId]/_components/room-constants.ts` is `text-foreground-400` (`#a1a1aa` on white = 2.5:1, fails AA; dark `#71717a` on `#27272a` also fails). The literal `<span className="text-sm text-foreground-400">or</span>` exists in `auth-gate/page.tsx:78` and `profiles/[id]/UpgradeAccountForm.tsx:116`. There are 108 `text-foreground-(300|400|500)` occurrences in `src/**/*.tsx`; heaviest: `SidebarPanel.tsx` (11), `PlanningPokerLanding.tsx` (9), `SpectatorCard.tsx` (7), `TopicSidebar.tsx`/`AvatarPicker.tsx`/`CreateRoomForm.tsx`/`auth-gate/page.tsx` (6 each).
- `theme/contrast.test.ts` already tests light `foreground-600` on all levels, `-500` on chrome/card, and `-500` ≥3:1 on canvas. It has no dark text test and no field test.
- `components/ui/Button.tsx` contains no `shadow`/`transition` classes; `Surface` already provides `interactive` (`transition-shadow hover:shadow-raise-lg`). 22 files contain `onClick`/`cursor-pointer`.
- `lint-design.mjs` (regex over string literals; groups a whole `cn()/clsx()` call as one element) currently has rules `surface-border`, `canvas-content1`, `hex-color`; suppression via `design-lint-ignore` comment (same/previous line); tests in `webapp/scripts/lint-design.test.mjs`; run in CI (`.github/workflows/ci-cd.yml:78`). It cannot know which surface an element sits on, so "text-foreground-500 on canvas" is **not** reliably detectable.
- **Leftover 5 is already true in code:** `src/lib/layout.ts` `showRightSidebar` returns true only for `/profiles*`, with `layout.test.ts`. Remaining work is documentation (STYLE §7.4 wording) and verification in the visual pass, not code.
- STYLE.md (734 lines): §0.2 holds both ladders as two stacked tables; §7 numbering jumps 7.10 -> 7.12; §7.13 is the chat note; grep shows no Q&A names (QuestionCard/TrendingTags/TopUsers) left. Task 7 re-verifies and fixes any other stale content.

## Decisions (locked here; change only with a recorded reason)

1. **Field fill (leftover 1).** Stop using `default-100` for fields. Two contextual fills, both from the surface ladder so they are guaranteed distinct from their host:
   - on a **card/chrome** (default): `--field-background` = `content3` (sunken tone, together with HeroUI's inset field shadow).
   - on the **canvas**: class `.field-on-canvas` re-defines `--field-background` = `content2` (white in light, `#27272a` in dark), applied via a new `onCanvas` prop on `TextInput` / `TextAreaField` / `SelectField`.
   Placeholder colour var set to `foreground-600` so it passes AA on both fills. A Vitest test asserts fill-vs-host contrast >= 1.08 for each context in both themes, and AA for foreground-600 on the fill.
2. **Text contrast policy (leftover 2).** Minimum tokens by host surface (both themes), enforced by a token test:
   | Text sits on | Body/small text min | Large text (>=18.66px bold / 24px) | Never |
   |---|---|---|---|
   | canvas (`bg-background`) | `foreground-600` | `foreground-500` | `-400`, `-300` |
   | chrome / card (`content1/2`) | `foreground-500` | `foreground-500` | `-400`, `-300` |
   | interactive / sunken (`content3`) | `foreground-600` | `foreground-600` | `-400`, `-300` |
   `foreground-300/400` are permitted only for disabled text, purely decorative icons, and in code with a `design-lint-ignore` + reason comment.
3. **Lint (leftover 4).** Add exactly one rule, `weak-text`: any unprefixed `text-foreground-300` or `text-foreground-400` token fails (reliably detectable, no surface knowledge needed). Text-on-canvas (>=600 vs >=500) is documented as a manual checklist item (STYLE.md §10) and walked in Part B.
4. **Hover/pressed shadows (leftover 3).** Clickable cards use `<Surface interactive>` or the equivalent `transition-shadow hover:shadow-raise-lg` pair; buttons get `shadow-raise-sm hover:shadow-raise-md active:shadow-inset-sm transition-shadow` for the default (primary) variant through the `Button.tsx` wrapper, per STYLE §7.10. No `transition-all`. Not lintable cheaply -> manual checklist.
5. **Right sidebar** stays profile-only; no code change.

## File Structure

| File | Responsibility | Task |
|---|---|---|
| `webapp/src/lib/theme/contrast.test.ts` | Token-level contrast policy tests (text + fields, both themes) | 1, 2 |
| `webapp/src/lib/theme/css.ts` (+`css.test.ts`) | Emit `--field-background`, `--field-placeholder`, `.field-on-canvas` | 2 |
| `webapp/src/components/ui/Field.tsx`, `SelectField.tsx` | `onCanvas` prop | 2 |
| call sites of `TextInput`/`TextAreaField`/`SelectField` | pass `onCanvas` where on the canvas | 2 |
| `room-constants.ts` + 100-odd class sites | contrast burn-down | 3 |
| `webapp/scripts/lint-design.mjs` (+`.test.mjs`) | `weak-text` rule | 4 |
| `webapp/src/components/ui/Button.tsx`, interactive cards | hover/pressed shadows | 5 |
| `webapp/STYLE.md` | 6e + new rules | 6 |
| (no files, browser) | Part B visual pass; fixes land in whatever files the findings touch | 7-9 |

---

# Part A — Code and audit tasks

### Task 0: Baseline and audit inventory (Model: Haiku)

**Files:** none modified. Scratch output in `/tmp/phase5-audit/` (not committed).

- [ ] **Step 1: Confirm green baseline**

```bash
cd /Users/vmelnichenko/personal/overflow-phase5/webapp
npx tsc --noEmit && npm test -- --run && npm run lint:design && npm run lint
```
Expected: tsc silent; Vitest all pass; `✔ design-system lint passed`; ESLint exits 0. If anything fails, stop and report (the branch is supposed to be green).

- [ ] **Step 2: Write audit inventories**

```bash
mkdir -p /tmp/phase5-audit && cd /Users/vmelnichenko/personal/overflow-phase5/webapp
grep -rnE "text-foreground-(300|400)\b" src --include='*.tsx' > /tmp/phase5-audit/weak-text.txt
grep -rnE "text-foreground-500\b" src --include='*.tsx' > /tmp/phase5-audit/fg500.txt
grep -rlE "<(TextInput|TextAreaField|SelectField)\b|<(Input|TextArea|Select)\b" src --include='*.tsx' > /tmp/phase5-audit/field-files.txt
grep -rnE "onClick|cursor-pointer" src --include='*.tsx' | grep -E "bg-content|Surface" > /tmp/phase5-audit/clickable-cards.txt
wc -l /tmp/phase5-audit/*.txt
```
Expected: `weak-text.txt` + `fg500.txt` together ~108 lines; `field-files.txt` ~18 files.

- [ ] **Step 3: Report** the four line counts and the file list. No commit.

---

### Task 1: Text-contrast policy tests (Model: Sonnet)

**Files:**
- Modify: `webapp/src/lib/theme/contrast.test.ts`

Encodes Decision 2 so tokens, not eyeballs, guarantee AA.

- [ ] **Step 1: Add the failing/guarding tests** (append to `contrast.test.ts`)

```ts
const THEMES = [["light", lightTheme], ["dark", darkTheme]] as const;

/** Policy from STYLE.md §3.4: minimum foreground shade per host surface. */
const POLICY = {
    canvas: {shade: 600, large: 500},
    chrome: {shade: 500, large: 500},
    card: {shade: 500, large: 500},
    interactive: {shade: 600, large: 600},
} as const;

function hosts(t: typeof lightTheme | typeof darkTheme) {
    return {
        canvas: t.background,
        chrome: t.content1.DEFAULT,
        card: t.content2.DEFAULT,
        interactive: t.content3.DEFAULT,
    } as const;
}

describe.each(THEMES)("%s text-contrast policy", (_name, t) => {
    const fg = t.foreground as unknown as Record<number, string>;
    const h = hosts(t);

    it.each(Object.entries(POLICY))("policy shade passes AA (4.5) on %s", (level, p) => {
        expect(contrastRatio(fg[p.shade], h[level as keyof typeof h])).toBeGreaterThanOrEqual(4.5);
    });

    it.each(Object.entries(POLICY))("large-text shade passes 3:1 on %s", (level, p) => {
        expect(contrastRatio(fg[p.large], h[level as keyof typeof h])).toBeGreaterThanOrEqual(3);
    });

    it("foreground-400 fails AA on cards in this theme (documents why it is banned)", () => {
        expect(contrastRatio(fg[400], h.card)).toBeLessThan(4.5);
    });
});
```

- [ ] **Step 2: Run**

Run: `cd webapp && npx vitest run src/lib/theme/contrast.test.ts`
Expected: pass. If a POLICY row fails in one theme (most likely dark `interactive` or light `canvas` large text), do NOT weaken the assertion: raise that row's shade by one step in `POLICY` *and* in Decision 2's table in this plan file and STYLE.md (Task 6), and note it in the commit body. If `foreground-400 fails AA` unexpectedly passes in a theme, delete that single `it` for that theme and mention it in the report.

- [ ] **Step 3: Commit**

```bash
git add webapp/src/lib/theme/contrast.test.ts
git commit -m "test(theme): encode text-contrast policy per surface for both themes"
```

---

### Task 2: Field fill on canvas and cards (Model: Sonnet)

**Files:**
- Modify: `webapp/src/lib/theme/css.ts`, `webapp/src/lib/theme/css.test.ts`, `webapp/src/lib/theme/contrast.test.ts`
- Modify: `webapp/src/components/ui/Field.tsx`, `webapp/src/components/ui/SelectField.tsx`
- Modify (call sites, per audit): files in `/tmp/phase5-audit/field-files.txt` — at least `src/app/(auth)/{login,signup,forgot-password,reset-password}/page.tsx`, `src/app/(main)/auth-gate/page.tsx`, `src/app/(main)/planning-poker/new/CreateRoomForm.tsx`, `src/app/(main)/planning-poker/[roomId]/_components/GuestNameGate.tsx`, `src/app/(main)/profiles/[id]/{EditProfileForm,UpgradeAccountForm}.tsx`, `src/app/(main)/admin/_components/AdminSearchForm.tsx`, `src/app/(main)/admin/users/UserRow.tsx`, `src/components/chat/{Composer,ModelSelect,TopicHeader,TopicItem,TopicSidebar}.tsx`

- [ ] **Step 1: Write failing token tests** (append to `contrast.test.ts`)

```ts
describe.each(THEMES)("%s field fills", (_name, t) => {
    const fg = t.foreground as unknown as Record<number, string>;

    it("on-card fill (content3) is distinguishable from the card and chrome", () => {
        expect(contrastRatio(t.content3.DEFAULT, t.content2.DEFAULT)).toBeGreaterThanOrEqual(1.08);
        expect(contrastRatio(t.content3.DEFAULT, t.content1.DEFAULT)).toBeGreaterThanOrEqual(1.08);
    });

    it("on-canvas fill (content2) is distinguishable from the canvas", () => {
        expect(contrastRatio(t.content2.DEFAULT, t.background)).toBeGreaterThanOrEqual(1.08);
    });

    it("placeholder (foreground-600) passes AA on both fills", () => {
        expect(contrastRatio(fg[600], t.content3.DEFAULT)).toBeGreaterThanOrEqual(4.5);
        expect(contrastRatio(fg[600], t.content2.DEFAULT)).toBeGreaterThanOrEqual(4.5);
    });
});
```
and in `css.test.ts`:
```ts
describe("themeCss field variables", () => {
    it("light: field is the sunken tone on cards and white on canvas", () => {
        const light = block(":root,.light{");
        expect(light).toContain("--field-background:#e4e4e7");
        expect(light).toContain("--field-placeholder:#52525b");
        expect(themeCss).toMatch(/:root \.field-on-canvas,\.light \.field-on-canvas\{--field-background:#ffffff\}/);
    });
    it("dark: field is content3 on cards and content2 on canvas", () => {
        const dark = block(".dark{");
        expect(dark).toContain("--field-background:#3f3f46");
        expect(themeCss).toMatch(/\.dark \.field-on-canvas\{--field-background:#27272a\}/);
    });
});
```

- [ ] **Step 2: Run, verify fail**

Run: `cd webapp && npx vitest run src/lib/theme`
Expected: `css.test.ts` field tests FAIL (current value is `default-100`); the contrast field tests may already pass (they test tokens) — that is fine; if the 1.08 floor fails on a theme, report the measured ratio and pick the next ladder step for that context, updating Decision 1.

- [ ] **Step 3: Implement in `css.ts`.** Replace the `--field-background` line and add the placeholder var; append the canvas override rules to `themeCss`. First check the real HeroUI placeholder variable name: `grep -rn "field-placeholder" node_modules/@heroui/styles/dist | head -3`; if it differs, use the real name in code and in the test above.

```ts
        `--field-background:${t.content3.DEFAULT}`,
        `--field-foreground:${fg.DEFAULT}`,
        `--field-placeholder:${fg["600"]}`,
```
```ts
export const themeCss =
    `:root,.light{${themeVars(lightTheme)}}` +
    `.dark{${themeVars(darkTheme)}}` +
    // Inputs placed directly on the page canvas: content3 would be too close to the canvas in
    // light mode, so lift them to the card tone (STYLE.md §7.8).
    `:root .field-on-canvas,.light .field-on-canvas{--field-background:${lightTheme.content2.DEFAULT}}` +
    `.dark .field-on-canvas{--field-background:${darkTheme.content2.DEFAULT}}`;
```
Note: `.dark` selector must beat `:root .field-on-canvas` by order, so keep the dark rule last (equal specificity is not the problem: `.dark .field-on-canvas` = 2 classes vs `:root .field-on-canvas` = pseudo-class+class, also 2; order decides, dark is last).

- [ ] **Step 4: `onCanvas` prop.** In `Field.tsx` add to `FieldChrome`:
```ts
    /** Set when the field sits directly on the page canvas (not inside a card): lifts the fill. */
    onCanvas?: boolean;
```
destructure it in `FieldShell` and pass `className={clsx(className, onCanvas && 'field-on-canvas')}` to `TextField` (add `import clsx from 'clsx'`); make sure `TextInput` and `TextAreaField` forward `onCanvas` to `FieldShell` (read the file: they spread props into `FieldShell`; if `onCanvas` is destructured out of native props, keep it out of the `<input>` spread). Do the same in `SelectField.tsx` on its root element.

- [ ] **Step 5: Classify call sites.** For each file in `field-files.txt`, decide by reading the JSX ancestors: is there an enclosing `Surface`/`bg-content*`/HeroUI `Card` between the page canvas and the input?
  - Inside a card/chrome -> leave as is.
  - Directly on `bg-background` (e.g. `AdminSearchForm`, `Composer` if it sits on the canvas rather than a `Surface`, `TopicHeader` title edit, `UserRow` filters, auth pages if the form is not wrapped in a card) -> add `onCanvas`.
  Record the classification (file -> card|canvas) in the commit body.

- [ ] **Step 6: Verify**

```bash
cd webapp && npx vitest run && npx tsc --noEmit && npm run lint:design && npm run lint
```
Expected: all green. (Real rendering is confirmed in Part B; this task cannot see pixels.)

- [ ] **Step 7: Commit**

```bash
git add webapp/src
git commit -m "fix(webapp): give HeroUI fields a visible fill on cards and canvas"
```

---

### Task 3: Text-contrast burn-down (Model: Sonnet)

**Files:**
- Modify: `webapp/src/app/(main)/planning-poker/[roomId]/_components/room-constants.ts` and every file in `/tmp/phase5-audit/weak-text.txt`; then the `foreground-500`-on-canvas sites from `/tmp/phase5-audit/fg500.txt`.

Goal: zero unprefixed `text-foreground-300|400` outside justified exceptions; no `text-foreground-500` small text directly on the canvas.

- [ ] **Step 1: Shared constant.** In `room-constants.ts` change
```ts
export const SECTION_LABEL = "text-xs font-semibold uppercase tracking-wide text-foreground-500";
```
(labels sit on cards/chrome; see Step 3 for the canvas case.) Fix the two `or` dividers: `auth-gate/page.tsx:78` and `profiles/[id]/UpgradeAccountForm.tsx:116` -> `text-foreground-500` (they sit inside cards; verify by reading ancestors, use `-600` if the ancestor is the canvas).

- [ ] **Step 2: Burn down `weak-text.txt`.** For each hit:
  - text on card/chrome -> `text-foreground-500`;
  - text on canvas or on `content3` -> `text-foreground-600`;
  - disabled state, or an icon with no text meaning -> keep, add `{/* design-lint-ignore: disabled */}` (or `// design-lint-ignore: decorative icon`) on the same/previous line. This is only legal for those two cases.
  Placeholders: use the `placeholder:` prefix only if hand-styled (not HeroUI), with `placeholder:text-foreground-600`.
  Hints for known hot spots: `SidebarPanel.tsx`, `SpectatorCard.tsx`, `PlanningPokerLanding.tsx`, `TopicSidebar.tsx` (timestamps/meta = `-500` on chrome), `AvatarPicker.tsx`, `CreateRoomForm.tsx` (card descriptions), `auth-gate/page.tsx` (guest card), `UpgradeAccountForm.tsx`.

- [ ] **Step 3: Audit `fg500.txt` for canvas hosts.** For each `text-foreground-500` occurrence, read ancestors; if the nearest background is the canvas (`bg-background` or none up to the layout) and the text is below 18.66 px bold / 24 px, change to `text-foreground-600`. Examples to check: page subtitles in `(main)/page.tsx`, `/admin` index, `planning-poker/page.tsx`, `chat/page.tsx` empty state, `not-found.tsx`, `error.tsx`, auth layout headings.

- [ ] **Step 4: Confirm** 
```bash
cd webapp && grep -rnE "text-foreground-(300|400)\b" src --include='*.tsx' | grep -v design-lint-ignore
```
Expected: no output (every remaining hit carries a `design-lint-ignore`). Then `npx tsc --noEmit && npx vitest run && npm run lint:design && npm run lint` -> green.

- [ ] **Step 5: Commit**

```bash
git add webapp/src
git commit -m "fix(webapp): raise low-contrast text tokens to AA per surface"
```

---

### Task 4: `weak-text` lint rule (Model: Sonnet)

**Files:**
- Modify: `webapp/scripts/lint-design.mjs`, `webapp/scripts/lint-design.test.mjs`

Must run after Task 3 (otherwise `lint:design` fails on existing hits).

- [ ] **Step 1: Failing tests** (add to `lint-design.test.mjs`, following the file's existing `findViolations(...)` style — read the file first and mirror its import/assert helpers):

```js
test("weak-text flags text-foreground-400 and -300", () => {
    const v = findViolations('const a = "text-sm text-foreground-400";', "src/x.tsx");
    assert.deepEqual(v.map(x => x.rule), ["weak-text"]);
    assert.equal(findViolations('const a = "text-foreground-300";', "src/x.tsx").length, 1);
});

test("weak-text allows -500 and above, variant-prefixed tokens, and ignore comments", () => {
    assert.equal(findViolations('const a = "text-foreground-500 text-foreground-600";', "src/x.tsx").length, 0);
    assert.equal(findViolations('const a = "hover:text-foreground-400";', "src/x.tsx").length, 0);
    assert.equal(
        findViolations('// design-lint-ignore: disabled\nconst a = "text-foreground-400";', "src/x.tsx").length, 0);
});
```

- [ ] **Step 2: Run, verify fail** — `cd webapp && node --test scripts/lint-design.test.mjs` (use whatever runner the existing file uses; check the top of it). Expected: the new tests FAIL.

- [ ] **Step 3: Implement** in `classRules`:
```js
const WEAK_TEXT = /^text-foreground-(300|400)$/;
// ...
    if (unprefixed.some(t => WEAK_TEXT.test(t))) {
        found.push({rule: "weak-text", message: "text-foreground-300/400 fails AA contrast: use -500 on cards, -600 on the canvas (STYLE.md §3.4)"});
    }
```
Update the file header comment: "enforces STYLE.md §1, §3.4 (text contrast), §5".

- [ ] **Step 4: Verify** — tests pass; `npm run lint:design` prints `✔ design-system lint passed` (if it flags leftovers, fix them as in Task 3 Step 2 rather than ignoring).

- [ ] **Step 5: Commit**
```bash
git add webapp/scripts
git commit -m "feat(lint): add weak-text rule banning foreground-300/400 text"
```

---

### Task 5: Hover and pressed shadows (Model: Sonnet)

**Files:**
- Modify: `webapp/src/components/ui/Button.tsx`; clickable cards from `/tmp/phase5-audit/clickable-cards.txt` and from Part B findings; `webapp/src/components/ui/Surface.test.ts` only if `surfaceClasses` changes (it should not).

- [ ] **Step 1: Inspect `Button.tsx`.** Read how it wraps HeroUI `Button` and which variants it exposes. Per STYLE §7.10, the default/primary variant should get `shadow-raise-sm hover:shadow-raise-md active:shadow-inset-sm transition-shadow duration-150`; `ghost`/`outline`/`tertiary` get none; `secondary` gets `hover:shadow-raise-sm transition-shadow`. Check what HeroUI v3 already applies (`grep -n "shadow" node_modules/@heroui/styles/dist/components/button*.css | head`): if HeroUI already has a pressed transform/shadow, add only what is missing; do not stack duplicates.

- [ ] **Step 2: Add a small pure helper and test** (logic is involved, so test it). In `Button.tsx` export:
```ts
export function buttonShadowClasses(variant: string | undefined): string {
    switch (variant ?? "primary") {
        case "primary":
        case "danger":
            return "shadow-raise-sm hover:shadow-raise-md active:shadow-inset-sm transition-shadow duration-150";
        case "secondary":
            return "hover:shadow-raise-sm transition-shadow duration-150";
        default:
            return "";
    }
}
```
Create `webapp/src/components/ui/Button.test.ts`:
```ts
import {describe, expect, it} from "vitest";
import {buttonShadowClasses} from "./Button";

describe("buttonShadowClasses", () => {
    it("raises the primary button and presses it inset", () => {
        expect(buttonShadowClasses(undefined)).toContain("active:shadow-inset-sm");
    });
    it("gives ghost/outline/tertiary no shadow", () => {
        for (const v of ["ghost", "outline", "tertiary"]) expect(buttonShadowClasses(v)).toBe("");
    });
    it("never uses transition-all", () => {
        for (const v of ["primary", "secondary", "danger", "ghost"]) {
            expect(buttonShadowClasses(v)).not.toContain("transition-all");
        }
    });
});
```
Wire it into the wrapper's `className` via `cn`/`clsx` (keep any caller `className` last). If importing `Button.tsx` in a node Vitest environment fails because of `'use client'`/HeroUI imports, move the helper to `webapp/src/components/ui/button-shadow.ts` and import it from both.

- [ ] **Step 3: Clickable-card sweep.** For each hit in `clickable-cards.txt` that is a *card-like clickable block* (not a button): convert to `<Surface interactive ...>` or add `transition-shadow hover:shadow-raise-lg`; remove `hover:bg-*` background shifts on raised cards and any `transition-all` (`grep -rn "transition-all" src --include='*.tsx'`; each must be replaced by `transition-shadow` or `transition-colors` as appropriate). List-row hovers (chat `TopicItem`, `SideMenu`) keep `hover:bg-content2` per STYLE §7.1/§7.13 — they are rows on chrome, not cards.

- [ ] **Step 4: Verify** — `cd webapp && npx vitest run && npx tsc --noEmit && npm run lint:design && npm run lint` -> green.

- [ ] **Step 5: Commit**
```bash
git add webapp/src
git commit -m "fix(webapp): consistent hover and pressed shadows for buttons and cards"
```

---

### Task 6: STYLE.md 6e (Model: Haiku)

**Files:** Modify `webapp/STYLE.md`.

- [ ] **Step 1: Light/dark ladder tables.** In §0.2 keep the two tables but add above them a short "Reading the ladder" note and add a **light-theme ladder table** (separate, after the light hex table) mapping role -> token -> level:

```markdown
#### Light-theme ladder (lighter = closer)

| Role | Token | Tone | Shadow |
|---|---|---|---|
| Page canvas | `background` | zinc-100 `#f4f4f5` (grey) | none |
| Chrome (nav, sidebars) | `content1` | zinc-50 `#fafafa` | `shadow-raise-sm` |
| Card | `content2` | white `#ffffff` | `shadow-raise-sm/md/lg` |
| Interactive / sunken | `content3` | zinc-200 `#e4e4e7` | `shadow-inset-*` |
| Inputs on a card | `--field-background` | = `content3` | HeroUI inset |
| Inputs on the canvas | `.field-on-canvas` | = `content2` | HeroUI inset |

Dark is the mirror: `#000` -> `#18181b` -> `#27272a` -> `#3f3f46`, same roles.
```
(State that the light ladder inverts the old "cards darker than canvas" behaviour; delete any sentence still claiming `background`/`content1` are white.)

- [ ] **Step 2: Contrast policy.** In §3.4 add the Decision 2 table (use the final shades from Task 1) plus: "`foreground-300/400` are banned for text (`lint:design` rule `weak-text`); disabled/decorative needs `design-lint-ignore`". Update §0.3 "Typical use" column so `foreground-400` reads "Disabled / decorative only (fails AA)".

- [ ] **Step 3: Fields.** Replace §7.8 body with the `TextInput`/`TextAreaField`/`SelectField` wrapper usage and the `onCanvas` rule: "on a card: default; directly on the canvas: pass `onCanvas`". Keep the raw-`<input>` snippet only if still accurate (`bg-content3` on cards, `bg-content2` on canvas).

- [ ] **Step 4: Surface usage.** Ensure §1.6 documents `Surface` props (`level`, `variant: raised|sunken|flat`, `elevation`, `interactive`, `rounded`, `as`) with 3 examples (card, sunken table/code, interactive card) and links to `Surface.tsx`; add a line that new card-like blocks must use `Surface`.

- [ ] **Step 5: Stale-example cleanup and numbering.** Renumber §7.12 -> §7.11 and §7.13 -> §7.12 (and fix every in-doc link/ToC reference: `grep -n "7\.1[0-9]" webapp/STYLE.md`). Re-run `grep -nE "Question|Trending|TopUsers|AnswerCard|reputation|Tag" webapp/STYLE.md`; replace any hit with a surviving example (PopularModels, `PlanningPokerLanding`, `ProfileChatStats`, chat components). §1.5 "Current violations" table: rewrite as "Historical fixes" or delete rows whose files no longer exist (`ls` each path).

- [ ] **Step 6: Chat surfaces (§7.12 after renumber).** Keep the existing bullets and verify them against `components/chat/{MessageBubble,TopicSidebar,Composer,CodeBlock}.tsx` (they must match the real classes; fix the doc, not the code, unless the code violates policy). Add: "Chat is full-width: the right sidebar is shown on `/profiles*` only (`src/lib/layout.ts`)" and make §7.4 say the same (PopularModels widget lives in the profile sidebar only).

- [ ] **Step 7: Hover/pressed + checklist.** §2.5/§7.10: state the Button rule from Task 5. Extend §10 Pre-Ship Checklist with: text-on-canvas >= `-600`; no `foreground-300/400` text; field on canvas has `onCanvas`; clickable card uses `Surface interactive`; checked at 375 px and in dark mode.

- [ ] **Step 8: Verify and commit**
```bash
cd webapp && grep -nE "^### 7\.[0-9]+" STYLE.md   # expect 7.1 ... 7.12 consecutive
git add webapp/STYLE.md
git commit -m "docs(webapp): update STYLE.md for grey-canvas ladder, contrast policy, Surface and fields"
```
Expected: sequence 7.1-7.12 with no gap.

---

# Part B — Visual pass (browser)

### Task 7: Bring the app up for viewing (Model: Sonnet)

**Files:** none (no edits; `webapp/.env.development` must stay untouched). Do not commit anything in this task.

- [ ] **Step 1: Read the browser skill** (`anthropic-skills:built-in-browser`), then state up front what is unreachable. Do not fabricate anything you cannot open.

- [ ] **Step 2: Check Docker.** `docker info >/dev/null 2>&1 && echo ok || echo "docker down"`. If down: report blocker, stop Part B (Part A is still complete and mergeable).

- [ ] **Step 3: Start the backend** in the background (the process must keep running):
```bash
cd /Users/vmelnichenko/personal/overflow-phase5/Overflow.AppHost && dotnet run
```
Use `run_in_background`. The Aspire dashboard port comes from `Overflow.AppHost/Properties/launchSettings.json` (`applicationUrl`, currently `http://localhost:5001` for the http profile; not necessarily the 18888 mentioned in CLAUDE.md): read the login URL printed in the `dotnet run` output and open it in the browser to see resource status. Wait (poll the output, e.g. `curl -s -o /dev/null -w '%{http_code}' http://localhost:8001/` for the YARP gateway) until keycloak, postgres, rabbitmq, redis, the services and the gateway are Running/Healthy; first start pulls images and can take several minutes. **Do not pull Ollama models**: if the `ollama` container starts, fine; chat sends will fail and that is expected.

- [ ] **Step 4: Start the webapp** in a second background process, using `.env.development` as-is:
```bash
cd /Users/vmelnichenko/personal/overflow-phase5/webapp && npm run dev
```
(`npm install` is already done.) Wait for `Ready` in its output, then open `http://localhost:3000` with `mcp__Claude_Browser__navigate`.

- [ ] **Step 5: Obtain test accounts (LOCAL dev app only).**
  - Seed users are in `docs/keycloak/overflow-local-realm.json`: `admin@overflow.local` (realm role `admin`, emailVerified), `user@overflow.local` (plain user), `ai-assistant@overflow.local`. Read their credential values from that file (`python3 -c` over `users[].credentials`; the passwords are local-dev seed values). Confirm the realm import is what Aspire uses: `grep -n -i "realm" Overflow.AppHost/AppHost.cs`; if the seed users are absent in the running Keycloak (sign-in fails), fall back to registering through the app's own `/signup` at `localhost:3000` with an obviously fake address (`phase5-user@example.test`) and a throwaway password you generate; for an admin, create it via the local Keycloak admin console (`http://localhost:6001`, admin credentials from the AppHost/Keycloak config in the repo) by assigning realm role `admin` to a signup-created user. Never use real credentials; never type a credential anywhere except the local app/Keycloak on localhost. Do not print passwords in your report.
  - Three sessions are needed: **guest** (click "continue as guest"/the app's guest flow: blocked from `/chat`, used for `/auth-gate`), **user**, **admin**. Use separate browser tabs or sign out between them.

- [ ] **Step 6: Smoke** — load `/`, `/planning-poker`, `/chat` as the user; screenshot each at desktop width. If a page 500s because a backend service is still starting, wait and retry; if it persists, record it as blocked.

---

### Task 8: Per-page visual pass (Model: Sonnet)

**Files:** none until a finding exists; fixes touch whichever file owns the element.

Set up the matrix. For each page below, view it in **light and dark** (toggle with the TopNav `ThemeToggle`, or `localStorage`/`next-themes` as the app does) at **desktop (>=1280 px)** and **mobile 375x812** (`mcp__Claude_Browser__resize_window` with preset `mobile`, then `desktop` again at the end). Take a screenshot of each combination (4 per page) and a `read_page`/`javascript_exec` check where text contrast needs numbers.

**Per-page checklist (apply every item to every page and state):**
1. **Surface level** — canvas is grey in light (zinc-100) / black in dark; cards are white (light) and raised; no `bg-content1` page canvas; lighter = closer.
2. **Redundant borders** — no visible hairline border between tonal levels (borders only per STYLE §5.2: focus rings, table row dividers, inputs' HeroUI ring).
3. **Text contrast** — body text on the canvas is `foreground-600`+; `-500` only large text on canvas; nothing `-400/-300`. Quick numeric check in the page: `getComputedStyle(el).color` vs the nearest opaque ancestor background, ratio >= 4.5 (3 for large). Spot-check at least: page subtitles, section labels, card descriptions, 'or' dividers, timestamps, empty states, placeholders.
4. **Input fills** — every input/select/textarea is visibly filled against its host (compare the screenshot; `.field-on-canvas` present when the host is the canvas).
5. **Hover / pressed shadows** — hover each clickable card/button: shadow animates (`transition-shadow`), no background flash/`transition-all`; pressed button shows inset shadow.
6. **Light + dark parity** — nothing hard-coded, no invisible element in either theme.
7. **Mobile 375 px** — no horizontal scroll (`document.documentElement.scrollWidth <= 375`), TopNav/SideMenu usable (drawer or collapsed), touch targets >= 40 px, long text wraps, cards don't overflow, composer not hidden by the on-screen keyboard area.
8. **Sidebar rule** — right sidebar visible only on `/profiles/*`.

**Pages / states (session in brackets):**

| # | Route | Session | Extra states to capture |
|---|---|---|---|
| 1 | `/` | user (+ guest) | empty/loaded, nav + SideMenu |
| 2 | `/planning-poker` | user | landing cards, hover on option cards |
| 3 | `/planning-poker/new` | user | form fields on card vs canvas, validation error state (submit empty) |
| 4 | `/planning-poker/[roomId]` | user (create a room first via #3) and guest (`GuestNameGate` by opening the room link in a guest session) | table, seats, card picker, sidebar panel, spectator, notice bar |
| 5 | `/profiles/[id]` | user | totals cards, heatmap, favourite model (may be empty without chats), UpgradeAccountForm when guest, EditProfileForm, right sidebar present |
| 6 | `/admin` , `/admin/users` | admin | table (sunken), search form (`AdminSearchForm` on canvas), row actions; also verify a non-admin is redirected/denied |
| 7 | `/admin/stats` | admin | charts in token colours, per-model table, empty state, AdminNav tab |
| 8 | `/chat` | user | empty state, sidebar + `NewChat`, `ModelSelect`, composer on canvas or `Surface`; guest is blocked (see #10) |
| 9 | `/chat/[topicId]` | user | create a topic via the UI; sending a message will fail without a model: capture the **error state** (bubble/toast/banner), topic header rename input, delete dialog, mobile sidebar toggle. Streaming and rating buttons on a real reply are **unviewable**: list them as unverified |
| 10 | `/auth-gate` | guest (redirected from `/chat` or `/questions/ask`-like protected route) | guest card, 'or' divider, UpgradeAccountForm-style fields |
| 11 | `/login` | signed out | form fields, Google button, links |
| 12 | `/signup` | signed out | validation errors |
| 13 | `/forgot-password` | signed out | |
| 14 | `/reset-password` | signed out | open directly; capture the invalid/expired-token state |
| 15 | `/verify-email` | signed out | open directly; capture whatever state renders without a token |
| 16 | `not-found` | any | visit `/definitely-missing` |
| 17 | `error` | any | trigger via a route that throws (e.g. a malformed profile id); if no reliable trigger exists, list as unviewable |
| 18 | Dialogs/overlays | user | CookiePreferencesModal, UserMenu dropdown, theme toggle, delete-confirm Dialog (overlay surface must be white/`--surface`, not blend with the canvas) |

- [ ] **Step 1: Walk the table.** For each row and each of the 4 combinations (light/dark x desktop/mobile) record PASS or a concrete finding: `route | theme | viewport | checklist item | element | observed | proposed token/class fix`. Keep the log in `/tmp/phase5-audit/findings.md` (scratch, not committed).

- [ ] **Step 2: Console and network hygiene** — `mcp__Claude_Browser__read_console_messages` with `onlyErrors: true` per page; note hydration warnings and failed requests that are caused by UI bugs (not by the absent Ollama model).

- [ ] **Step 3: Before-screenshots.** For every page with a finding keep the screenshot taken before the fix (they go in the PR description as "before/after", spec 6d).

---

### Task 9: Fix findings and re-verify (Model: Sonnet)

**Files:** whatever the findings touch (never `webapp/.env.development`).

- [ ] **Step 1: Group findings by cause**, not by page (e.g. all "input invisible on canvas" -> one `onCanvas` sweep). Fix using the STYLE.md rules (tokens/`Surface`/`onCanvas`/contrast policy); no hex colours, no new borders, no `transition-all`.

- [ ] **Step 2: Per group:** edit -> hot reload -> re-screenshot the affected combination (after-screenshot) -> if the fix involved logic (a helper, a token), add or extend a Vitest test first -> commit:
```bash
cd /Users/vmelnichenko/personal/overflow-phase5/webapp && npx tsc --noEmit && npx vitest run && npm run lint:design
git add <files>
git commit -m "fix(webapp): <what> on <pages>"
```
One commit per cause. If a finding needs a token change (colors.ts), re-run `src/lib/theme` tests and update STYLE.md tables in the same commit.

- [ ] **Step 3: Re-walk** every page that had a finding, in all 4 combinations, until PASS.

- [ ] **Step 4: Unviewable list.** Produce the final list of things that could not be viewed with the reason (expected entries: streaming assistant reply, rating buttons on a real reply, stop-generation, favourite model/heatmap with real data, any `error.tsx` trigger that could not be reproduced, any service that failed to start). Put it in the PR description draft, not in the repo.

- [ ] **Step 5: Shut down.** Stop the `npm run dev` and `dotnet run` processes (`mcp__terminal__stop_terminal_tab` or kill the background shells) and `resize_window` back to `desktop`. `git status` must show no stray files (`webapp/.env.development` unmodified: `git diff --stat -- webapp/.env.development` prints nothing).

---

# Part C — Final verification

### Task 10: Full verification (Model: Haiku)

- [ ] **Step 1: Backend** (Q&A removal and earlier phases untouched here, but verify nothing regressed):
```bash
cd /Users/vmelnichenko/personal/overflow-phase5 && dotnet build Overflow.slnx 2>&1 | tail -5
```
(use the actual solution file: `ls *.sln*`). Expected: `Build succeeded.` with 0 errors.
```bash
dotnet test 2>&1 | tail -15
```
Expected: all pass. Docker-gated integration tests (Testcontainers) either run or are reported as skipped: state which; do not gloss over skips.

- [ ] **Step 2: Webapp**
```bash
cd /Users/vmelnichenko/personal/overflow-phase5/webapp
npm test -- --run          # Vitest: all pass, includes new contrast/css/Button tests
npx tsc --noEmit           # silent
npm run lint               # exit 0
npm run lint:design        # ✔ design-system lint passed
node --test scripts/lint-design.test.mjs   # new weak-text tests pass (or the runner the file uses)
npm run build              # Next build succeeds
```
Report the actual tail of each output.

- [ ] **Step 3: Grep gates**
```bash
grep -rnE "text-foreground-(300|400)\b" src --include='*.tsx' | grep -v design-lint-ignore   # no output
grep -rn "transition-all" src --include='*.tsx'                                              # no output
grep -rnE "^### 7\.[0-9]+" STYLE.md                                                         # 7.1..7.12 consecutive
git diff --stat main -- webapp/.env.development                                              # empty
```

- [ ] **Step 4:** Report results; if everything is green, no commit is needed. Do not push.

---

## Phase 5 done when

- `contrast.test.ts` encodes the per-surface text policy and field-fill contrast for light and dark, and passes.
- Inputs have a visible fill on cards and on the canvas in both themes (`onCanvas` applied wherever the host is the canvas), confirmed visually in Part B.
- No `text-foreground-300/400` text outside `design-lint-ignore`d disabled/decorative cases; `lint:design` enforces it (`weak-text`); text on the canvas is `-600`+ (manual rule documented in STYLE.md §3.4/§10).
- Buttons and clickable cards share the documented hover/pressed shadow behaviour; no `transition-all`.
- Every surviving page in Task 8's table has been viewed in light/dark x desktop/375 px (or is listed as unviewable with a reason), findings fixed and re-verified; before/after screenshots are ready for the PR.
- STYLE.md has the separate light-theme ladder table, contrast policy, field rules, `Surface` usage, consecutive §7 numbering, no stale Q&A examples, the chat surface note and the profile-only sidebar note.
- Full verification (Task 10) is green: `dotnet build`, tests, `npm test`, `tsc`, `lint`, `lint:design`, `build`.
- `webapp/.env.development` is unmodified.

## Self-review notes

- Spec 6d page list: covered by Task 8 rows 1-17 (+ `/admin` index and overlays as additions). 6e: Task 6. 6a/6b/6c already done in Phase 0 and extended by Tasks 1-5.
- Leftovers 1-7 map to Tasks 2, 1/3, 5, 4, 6 (sidebar verified in Task 8 item 8), 6, and Task 8 (mobile/dark).
- Cross-task names used consistently: `onCanvas`, `.field-on-canvas`, `--field-background`, `weak-text`, `buttonShadowClasses`, `POLICY`.
