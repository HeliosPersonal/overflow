# Phase 0 — Design-System Foundation Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix the light-theme surface ladder (grey canvas, white cards), add a `Surface` primitive, and enforce the border/canvas/hex rules with an automated `lint:design` check in CI.

**Architecture:** Tokens stay the single source of truth in `webapp/src/lib/theme/colors.ts`. The new `surfaceClasses()` helper and `<Surface>` component encapsulate the `bg-contentN` + shadow pair. A dependency-free Node script scans `src/**/*.{ts,tsx}` string literals for forbidden class combinations. Vitest is introduced as the webapp test runner. Phase 2 reuses it.

**Tech Stack:** Next.js 16, React 19, Tailwind 4, HeroUI 3, Vitest, Node 26, GitHub Actions.

**Spec:** §6 of [`2026-12-09-chat-rework-design.md`](../specs/2026-12-09-chat-rework-design.md) (items 6a, 6b, 6c). Items 6d and 6e are Phase 5.

**Spec deviation (intentional):** Vitest is introduced here instead of Phase 2, because Phase 0 already needs a test runner for the lint script and the contrast helper.

---

## File Structure

| File | Action | Responsibility |
|---|---|---|
| `webapp/vitest.config.ts` | Create | Vitest config with the `@/` alias |
| `webapp/package.json` | Modify | `test`, `lint:design` scripts; `vitest` devDependency |
| `webapp/scripts/lint-design.mjs` | Create | `findViolations()` + CLI that walks `src/` |
| `webapp/scripts/lint-design.test.mjs` | Create | Tests for every rule + ignore mechanics |
| `webapp/src/lib/theme/contrast.ts` | Create | WCAG contrast-ratio helper |
| `webapp/src/lib/theme/contrast.test.ts` | Create | Locks the light/dark ladder's contrast guarantees |
| `webapp/src/lib/theme/colors.ts` | Modify | New light-theme surface values |
| `webapp/src/components/ui/Surface.tsx` | Create | `surfaceClasses()` + `<Surface>` |
| `webapp/src/components/ui/Surface.test.ts` | Create | Class-composition tests |
| Pages/components flagged by the linter | Modify | Remove borders/canvas misuse, migrate cards to `Surface` |
| `.github/workflows/ci-cd.yml` | Modify | Node setup + `npm ci` + `npm test` + `npm run lint:design` |

---

### Task 1: Add Vitest

**Files:**
- Create: `webapp/vitest.config.ts`
- Modify: `webapp/package.json`

- [ ] **Step 1: Install Vitest**

Run (from `webapp/`): `npm install -D vitest`
Expected: `package.json` devDependencies gains `"vitest": "^<latest>"`, and `package-lock.json` updates.

- [ ] **Step 2: Create `webapp/vitest.config.ts`**

```ts
import {defineConfig} from "vitest/config";
import path from "node:path";

export default defineConfig({
    resolve: {
        alias: {"@": path.resolve(__dirname, "src")},
    },
    test: {
        include: ["src/**/*.test.{ts,tsx}", "scripts/**/*.test.mjs"],
        environment: "node",
    },
});
```

- [ ] **Step 3: Add scripts to `webapp/package.json`**

In `"scripts"`, after `"lint": "eslint"`, add:

```json
    "test": "vitest run",
    "lint:design": "node scripts/lint-design.mjs"
```

- [ ] **Step 4: Verify the runner starts**

Run: `npm test`
Expected: Vitest reports `No test files found` and exits with code 1. That is fine at this point. The next tasks add tests.

- [ ] **Step 5: Commit**

```bash
git add webapp/vitest.config.ts webapp/package.json webapp/package-lock.json
git commit -m "build(webapp): add vitest test runner"
```

---

### Task 2: `lint:design` rule engine (TDD)

**Files:**
- Create: `webapp/scripts/lint-design.test.mjs`
- Create: `webapp/scripts/lint-design.mjs`

Rules (from STYLE.md §1 and §5):
- `surface-border`: an element's class list has an unprefixed `bg-content1..4` **and** a full `border` with a neutral colour (`border-content1..4` or `border-divider`, optional `/opacity`). Side borders (`border-b`, …) and branded borders (`border-primary…`) are allowed.
- `canvas-content1`: unprefixed `bg-content1` together with `h-full`, `min-h-full` or `min-h-screen` (a page canvas must be `bg-background`, which `<main>` already provides).
- `hex-color`: a hex colour (`#abc`, `#aabbcc`, `#aabbccdd`) inside any string literal of a `.tsx` file. Files under `src/lib/theme/` are exempt.
- A violation is suppressed when its line or the previous line contains `design-lint-ignore`.
- Legacy Q&A files that Phase 4 deletes are skipped.

- [ ] **Step 1: Write the failing tests**

`webapp/scripts/lint-design.test.mjs`:

```js
import {describe, expect, it} from "vitest";
import {findViolations, isIgnoredPath} from "./lint-design.mjs";

const tsx = "src/app/x/Page.tsx";

describe("surface-border", () => {
    it("flags bg-content + border + neutral border colour", () => {
        const src = `<div className="p-4 bg-content2 border border-content3 rounded-2xl"/>`;
        expect(findViolations(src, tsx).map(v => v.rule)).toEqual(["surface-border"]);
    });

    it("flags opacity-suffixed neutral border colour", () => {
        const src = `<div className="bg-content1 border border-content3/50"/>`;
        expect(findViolations(src, tsx).map(v => v.rule)).toEqual(["surface-border"]);
    });

    it("allows side borders", () => {
        const src = `<tr className="bg-content2 border-b border-content3"/>`;
        expect(findViolations(src, tsx)).toEqual([]);
    });

    it("allows branded borders", () => {
        const src = `<input className="bg-content1 border border-primary"/>`;
        expect(findViolations(src, tsx)).toEqual([]);
    });

    it("ignores variant-prefixed background", () => {
        const src = `<tr className="border border-content3 hover:bg-content3"/>`;
        expect(findViolations(src, tsx)).toEqual([]);
    });
});

describe("canvas-content1", () => {
    it("flags bg-content1 used as a page canvas", () => {
        const src = `<div className="min-h-full bg-content1 flex"/>`;
        expect(findViolations(src, tsx).map(v => v.rule)).toEqual(["canvas-content1"]);
    });

    it("flags canvas constants in .ts files", () => {
        const src = `export const FULL = "min-h-full bg-content1 flex items-center";`;
        expect(findViolations(src, "src/app/x/consts.ts").map(v => v.rule)).toEqual(["canvas-content1"]);
    });

    it("allows bg-content1 chrome without full height", () => {
        const src = `<header className="h-14 bg-content1 shadow-raise-sm"/>`;
        expect(findViolations(src, tsx)).toEqual([]);
    });
});

describe("hex-color", () => {
    it("flags hex inside a tsx string literal", () => {
        const src = `<div style={{color: "#ff0000"}}/>`;
        expect(findViolations(src, tsx).map(v => v.rule)).toEqual(["hex-color"]);
    });

    it("flags hex inside a Tailwind arbitrary value", () => {
        const src = `<div className="bg-[#fafafa]"/>`;
        expect(findViolations(src, tsx).map(v => v.rule)).toEqual(["hex-color"]);
    });

    it("does not apply to .ts files", () => {
        expect(findViolations(`const c = "#ffffff";`, "src/lib/x.ts")).toEqual([]);
    });

    it("exempts the theme folder", () => {
        expect(findViolations(`const c = "#ffffff";`, "src/lib/theme/Swatch.tsx")).toEqual([]);
    });
});

describe("mechanics", () => {
    it("reports 1-based line numbers", () => {
        const src = `const a = 1;\n\n<div className="min-h-full bg-content1"/>`;
        expect(findViolations(src, tsx)[0].line).toBe(3);
    });

    it("honours design-lint-ignore on the same line", () => {
        const src = `<div className="min-h-full bg-content1"/> {/* design-lint-ignore */}`;
        expect(findViolations(src, tsx)).toEqual([]);
    });

    it("honours design-lint-ignore on the previous line", () => {
        const src = `{/* design-lint-ignore */}\n<div className="min-h-full bg-content1"/>`;
        expect(findViolations(src, tsx)).toEqual([]);
    });

    it("scans multi-line template literals", () => {
        const src = "<aside className={`bg-content1\n  border border-content3 ${x}`}/>";
        expect(findViolations(src, tsx).map(v => v.rule)).toEqual(["surface-border"]);
    });

    it("skips legacy Q&A paths", () => {
        expect(isIgnoredPath("src/app/(main)/questions/page.tsx")).toBe(true);
        expect(isIgnoredPath("src/components/TrendingTags.tsx")).toBe(true);
        expect(isIgnoredPath("src/app/(main)/planning-poker/page.tsx")).toBe(false);
    });
});
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `npm test -- scripts/lint-design.test.mjs`
Expected: FAIL. Vitest reports it cannot resolve `./lint-design.mjs`.

- [ ] **Step 3: Implement `webapp/scripts/lint-design.mjs`**

```js
#!/usr/bin/env node
/**
 * Design-system linter: enforces STYLE.md §1 (surface ladder) and §5 (border policy).
 * Scans every string literal in src/**\/*.{ts,tsx}. Suppress a finding with a
 * `design-lint-ignore` comment on the same or the previous line.
 */
import {readdirSync, readFileSync, statSync} from "node:fs";
import path from "node:path";
import {fileURLToPath} from "node:url";

// Removed in Phase 4 (Q&A deletion). Do not spend effort fixing them.
const LEGACY_QA_PATHS = [
    "src/app/(main)/questions/",
    "src/app/(main)/admin/tags/",
    "src/components/TopUsers.tsx",
    "src/components/TrendingTags.tsx",
    "src/components/rte/",
];

const STRING_LITERAL = /"((?:[^"\\\n]|\\.)*)"|'((?:[^'\\\n]|\\.)*)'|`((?:[^`\\]|\\.)*)`/g;
const HEX = /#(?:[0-9a-fA-F]{8}|[0-9a-fA-F]{6}|[0-9a-fA-F]{3})\b/;
const SURFACE_BG = /^bg-content[1-4](\/\d+)?$/;
const NEUTRAL_BORDER_COLOR = /^border-(content[1-4]|divider)(\/\d+)?$/;
const FULL_HEIGHT = new Set(["h-full", "min-h-full", "min-h-screen"]);

export function isIgnoredPath(relPath) {
    const p = relPath.split(path.sep).join("/");
    return LEGACY_QA_PATHS.some(prefix => p.startsWith(prefix));
}

function lineOf(source, index) {
    let line = 1;
    for (let i = 0; i < index; i++) if (source.charCodeAt(i) === 10) line++;
    return line;
}

function isSuppressed(lines, line) {
    const current = lines[line - 1] ?? "";
    const previous = lines[line - 2] ?? "";
    return current.includes("design-lint-ignore") || previous.includes("design-lint-ignore");
}

function classRules(tokens) {
    const unprefixed = tokens.filter(t => !t.includes(":"));
    const found = [];

    const hasSurfaceBg = unprefixed.some(t => SURFACE_BG.test(t));
    const hasFullBorder = unprefixed.includes("border");
    const hasNeutralBorderColor = unprefixed.some(t => NEUTRAL_BORDER_COLOR.test(t));
    if (hasSurfaceBg && hasFullBorder && hasNeutralBorderColor) {
        found.push({rule: "surface-border", message: "bg-content* with a neutral border: let the tone separate (STYLE.md §5)"});
    }

    const hasContent1 = unprefixed.includes("bg-content1");
    const isFullHeight = unprefixed.some(t => FULL_HEIGHT.has(t));
    if (hasContent1 && isFullHeight) {
        found.push({rule: "canvas-content1", message: "page canvas must be bg-background, not bg-content1 (STYLE.md §1)"});
    }
    return found;
}

export function findViolations(source, relPath) {
    const p = relPath.split(path.sep).join("/");
    const isTsx = p.endsWith(".tsx");
    const hexExempt = p.startsWith("src/lib/theme/");
    const lines = source.split("\n");
    const violations = [];

    for (const match of source.matchAll(STRING_LITERAL)) {
        const literal = match[1] ?? match[2] ?? match[3] ?? "";
        const line = lineOf(source, match.index);
        if (isSuppressed(lines, line)) continue;

        const tokens = literal.split(/\s+/).filter(Boolean);
        for (const v of classRules(tokens)) violations.push({...v, line});

        if (isTsx && !hexExempt && HEX.test(literal)) {
            violations.push({rule: "hex-color", message: "hex colour in markup: use a semantic token", line});
        }
    }
    return violations;
}

function walk(dir, out = []) {
    for (const name of readdirSync(dir)) {
        const full = path.join(dir, name);
        if (statSync(full).isDirectory()) walk(full, out);
        else if (/\.(ts|tsx)$/.test(name) && !/\.test\.tsx?$/.test(name)) out.push(full);
    }
    return out;
}

function main() {
    const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
    const files = walk(path.join(root, "src"));
    let count = 0;
    for (const file of files) {
        const rel = path.relative(root, file);
        if (isIgnoredPath(rel)) continue;
        for (const v of findViolations(readFileSync(file, "utf8"), rel)) {
            console.log(`${rel}:${v.line}  ${v.rule}  ${v.message}`);
            count++;
        }
    }
    if (count > 0) {
        console.error(`\n✖ ${count} design-system violation(s)`);
        process.exit(1);
    }
    console.log("✔ design-system lint passed");
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
    main();
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `npm test -- scripts/lint-design.test.mjs`
Expected: PASS, all 17 tests.

- [ ] **Step 5: Run the linter against the codebase to get the baseline**

Run: `npm run lint:design`
Expected: exit code 1 with a list of `surface-border` and `canvas-content1` findings in planning-poker, profile, auth-gate, admin, SupportMeButton, CookieSettingsButton and SearchInput files. Save the output; Task 6 burns this list down to zero.

- [ ] **Step 6: Commit**

```bash
git add webapp/scripts/lint-design.mjs webapp/scripts/lint-design.test.mjs
git commit -m "feat(webapp): add design-system linter for surface, canvas and hex rules"
```

---

### Task 3: Contrast helper (TDD)

**Files:**
- Create: `webapp/src/lib/theme/contrast.test.ts`
- Create: `webapp/src/lib/theme/contrast.ts`

- [ ] **Step 1: Write the failing tests for the helper**

`webapp/src/lib/theme/contrast.test.ts`:

```ts
import {describe, expect, it} from "vitest";
import {contrastRatio} from "./contrast";

describe("contrastRatio", () => {
    it("is 21 for black on white", () => {
        expect(contrastRatio("#000000", "#ffffff")).toBeCloseTo(21, 1);
    });

    it("is 1 for identical colours", () => {
        expect(contrastRatio("#71717a", "#71717a")).toBeCloseTo(1, 5);
    });

    it("is symmetric", () => {
        expect(contrastRatio("#52525b", "#f4f4f5")).toBeCloseTo(contrastRatio("#f4f4f5", "#52525b"), 5);
    });

    it("supports 3-digit hex", () => {
        expect(contrastRatio("#000", "#fff")).toBeCloseTo(21, 1);
    });
});
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `npm test -- src/lib/theme/contrast.test.ts`
Expected: FAIL with `Failed to resolve import "./contrast"`.

- [ ] **Step 3: Implement `webapp/src/lib/theme/contrast.ts`**

```ts
/** WCAG 2.x relative-luminance contrast ratio between two hex colours. */
function channel(c: number): number {
    const s = c / 255;
    return s <= 0.03928 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4);
}

function luminance(hex: string): number {
    let h = hex.replace("#", "");
    if (h.length === 3) h = h.split("").map(ch => ch + ch).join("");
    const r = parseInt(h.slice(0, 2), 16);
    const g = parseInt(h.slice(2, 4), 16);
    const b = parseInt(h.slice(4, 6), 16);
    return 0.2126 * channel(r) + 0.7152 * channel(g) + 0.0722 * channel(b);
}

export function contrastRatio(a: string, b: string): number {
    const [hi, lo] = [luminance(a), luminance(b)].sort((x, y) => y - x);
    return (hi + 0.05) / (lo + 0.05);
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `npm test -- src/lib/theme/contrast.test.ts`
Expected: PASS, 4 tests.

- [ ] **Step 5: Commit**

```bash
git add webapp/src/lib/theme/contrast.ts webapp/src/lib/theme/contrast.test.ts
git commit -m "feat(webapp): add WCAG contrast helper"
```

---

### Task 4: Light-theme surface ladder (TDD on the token contract)

**Files:**
- Modify: `webapp/src/lib/theme/contrast.test.ts`
- Modify: `webapp/src/lib/theme/colors.ts` (the `lightTheme` object)

Target ladder (lighter = closer), mirroring dark:

| Level | Token | Before | After |
|---|---|---|---|
| 0 canvas | `background` | `#FFFFFF` | `zinc[100]` `#f4f4f5` |
| 1 chrome | `content1` | `#ffffff` | `zinc[50]` `#fafafa` |
| 2 card | `content2` | `zinc[100]` | `#ffffff` |
| 3 interactive | `content3` | `zinc[200]` | `zinc[200]` (unchanged) |
| 4 pressed | `content4` | `zinc[300]` | `zinc[300]` (unchanged) |

Text-contrast contract this locks in: `foreground-600` and darker pass AA (≥ 4.5) on **every** level. `foreground-500` passes AA on cards (`content2`) and chrome (`content1`). On the canvas it only needs ≥ 3 (large text / headings). Body text placed directly on the canvas must use `foreground-600`+; Phase 5 audits this.

- [ ] **Step 1: Add the failing ladder tests**

Append to `webapp/src/lib/theme/contrast.test.ts`:

```ts
import {darkTheme, lightTheme} from "./colors";

function lum(hex: string): number {
    // reuse contrast against black as a monotonic proxy for lightness
    return contrastRatio(hex, "#000000");
}

describe.each([
    ["light", lightTheme],
    ["dark", darkTheme],
])("%s surface ladder", (_name, t) => {
    it("gets strictly lighter from canvas to card", () => {
        expect(lum(t.content1.DEFAULT)).toBeGreaterThan(lum(t.background));
        expect(lum(t.content2.DEFAULT)).toBeGreaterThan(lum(t.content1.DEFAULT));
    });
});

describe("light theme text contrast", () => {
    const t = lightTheme;
    const levels = {
        canvas: t.background,
        chrome: t.content1.DEFAULT,
        card: t.content2.DEFAULT,
        interactive: t.content3.DEFAULT,
    };

    it.each(Object.entries(levels))("foreground-600 passes AA on %s", (_lvl, bg) => {
        expect(contrastRatio(t.foreground[600], bg)).toBeGreaterThanOrEqual(4.5);
    });

    it.each([["chrome", levels.chrome], ["card", levels.card]])("foreground-500 passes AA on %s", (_lvl, bg) => {
        expect(contrastRatio(t.foreground[500], bg)).toBeGreaterThanOrEqual(4.5);
    });

    it("foreground-500 passes large-text AA on canvas", () => {
        expect(contrastRatio(t.foreground[500], levels.canvas)).toBeGreaterThanOrEqual(3);
    });
});
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `npm test -- src/lib/theme/contrast.test.ts`
Expected: FAIL. `light surface ladder › gets strictly lighter from canvas to card` fails, because today `content1 === background` and `content2` is darker than both.

- [ ] **Step 3: Change `lightTheme` in `webapp/src/lib/theme/colors.ts`**

Replace the `background` line and the four `content*` lines inside `export const lightTheme = { … }`:

```ts
export const lightTheme = {
  // Grey canvas → near-white chrome → white cards: lighter = closer (STYLE.md §1).
  background: zinc[100],
```

and

```ts
  content1: { DEFAULT: zinc[50],   foreground: "#11181C" }, // chrome: nav, sidebars
  content2: { DEFAULT: "#ffffff",  foreground: zinc[800] }, // cards
  content3: { DEFAULT: zinc[200],  foreground: zinc[700] }, // interactive / sunken
  content4: { DEFAULT: zinc[300],  foreground: zinc[600] }, // pressed
```

Leave every other key untouched.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `npm test -- src/lib/theme/contrast.test.ts`
Expected: PASS, all tests (4 helper + 2 ladder + 7 contrast).

- [ ] **Step 5: Commit**

```bash
git add webapp/src/lib/theme/colors.ts webapp/src/lib/theme/contrast.test.ts
git commit -m "fix(webapp): light theme uses grey canvas and white cards"
```

---

### Task 5: `Surface` primitive (TDD)

**Files:**
- Create: `webapp/src/components/ui/Surface.test.ts`
- Create: `webapp/src/components/ui/Surface.tsx`

- [ ] **Step 1: Write the failing tests**

`webapp/src/components/ui/Surface.test.ts`:

```ts
import {describe, expect, it} from "vitest";
import {surfaceClasses} from "./Surface";

describe("surfaceClasses", () => {
    it("defaults to a raised level-2 card with rounded corners", () => {
        expect(surfaceClasses()).toBe("bg-content2 shadow-raise-sm rounded-2xl");
    });

    it("supports sunken surfaces", () => {
        expect(surfaceClasses({level: 3, variant: "sunken", elevation: "md"}))
            .toBe("bg-content3 shadow-inset-md rounded-2xl");
    });

    it("supports flat chrome without shadow or rounding", () => {
        expect(surfaceClasses({level: 1, variant: "flat", rounded: false})).toBe("bg-content1");
    });

    it("adds hover elevation for interactive raised surfaces", () => {
        expect(surfaceClasses({interactive: true}))
            .toBe("bg-content2 shadow-raise-sm rounded-2xl transition-shadow hover:shadow-raise-lg");
    });

    it("never emits a border class", () => {
        for (const level of [1, 2, 3] as const) {
            for (const variant of ["raised", "sunken", "flat"] as const) {
                expect(surfaceClasses({level, variant})).not.toMatch(/\bborder\b/);
            }
        }
    });
});
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `npm test -- src/components/ui/Surface.test.ts`
Expected: FAIL with `Failed to resolve import "./Surface"`.

- [ ] **Step 3: Implement `webapp/src/components/ui/Surface.tsx`**

```tsx
import clsx from "clsx";
import React from "react";

export type SurfaceLevel = 1 | 2 | 3;
export type SurfaceVariant = "raised" | "sunken" | "flat";
export type SurfaceElevation = "sm" | "md" | "lg";

export interface SurfaceStyle {
    level?: SurfaceLevel;
    variant?: SurfaceVariant;
    elevation?: SurfaceElevation;
    interactive?: boolean;
    rounded?: boolean;
}

const BG: Record<SurfaceLevel, string> = {
    1: "bg-content1",
    2: "bg-content2",
    3: "bg-content3",
};

const SHADOW: Record<Exclude<SurfaceVariant, "flat">, Record<SurfaceElevation, string>> = {
    raised: {sm: "shadow-raise-sm", md: "shadow-raise-md", lg: "shadow-raise-lg"},
    sunken: {sm: "shadow-inset-sm", md: "shadow-inset-md", lg: "shadow-inset-md"},
};

/**
 * Class list for a depth-system surface (STYLE.md §1–2). Tone + shadow carry the
 * separation, so this never emits a border.
 */
export function surfaceClasses({
    level = 2,
    variant = "raised",
    elevation = "sm",
    interactive = false,
    rounded = true,
}: SurfaceStyle = {}): string {
    return clsx(
        BG[level],
        variant !== "flat" && SHADOW[variant][elevation],
        rounded && "rounded-2xl",
        interactive && variant === "raised" && "transition-shadow hover:shadow-raise-lg",
    );
}

type SurfaceTag = "div" | "section" | "article" | "aside" | "li" | "header" | "footer";

export interface SurfaceProps extends SurfaceStyle, React.HTMLAttributes<HTMLElement> {
    as?: SurfaceTag;
}

export function Surface({
    as: Tag = "div",
    level,
    variant,
    elevation,
    interactive,
    rounded,
    className,
    ...rest
}: SurfaceProps) {
    return (
        <Tag
            className={clsx(surfaceClasses({level, variant, elevation, interactive, rounded}), className)}
            {...rest}
        />
    );
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `npm test -- src/components/ui/Surface.test.ts`
Expected: PASS, 5 tests.

- [ ] **Step 5: Commit**

```bash
git add webapp/src/components/ui/Surface.tsx webapp/src/components/ui/Surface.test.ts
git commit -m "feat(webapp): add Surface primitive for the depth system"
```

---

### Task 6: Burn down linter findings

**Files (from the Task 2 baseline; re-run the linter for the authoritative list):**
- Modify: `webapp/src/app/(main)/planning-poker/PlanningPokerLanding.tsx`
- Modify: `webapp/src/app/(main)/planning-poker/new/CreateRoomForm.tsx`
- Modify: `webapp/src/app/(main)/planning-poker/[roomId]/RoomClient.tsx`
- Modify: `webapp/src/app/(main)/planning-poker/[roomId]/_components/{room-constants.ts,GuestNameGate.tsx,SpectatorCard.tsx,ParticipantSeat.tsx,CenterTable.tsx,EstimationStrip.tsx,RoomHeader.tsx,SidebarPanel.tsx,CardPicker.tsx}`
- Modify: `webapp/src/app/(main)/profiles/[id]/{page.tsx,ProfileDetailed.tsx,UpgradeAccountForm.tsx}`
- Modify: `webapp/src/app/(main)/auth-gate/page.tsx`
- Modify: `webapp/src/app/(main)/admin/layout.tsx`
- Modify: `webapp/src/components/{SupportMeButton.tsx,cookie/CookieSettingsButton.tsx,nav/SearchInput.tsx}`
- Modify: `webapp/src/components/LayoutShell.tsx`

**Fix rules (apply per finding):**

| Finding | Situation | Replace with |
|---|---|---|
| `canvas-content1` | Page wrapper `min-h-full bg-content1 …` / `h-full bg-content1 …` | Drop `bg-content1` (keep the rest). `<main>` already paints `bg-background`. |
| `surface-border` | Card/panel: `rounded-2xl bg-content2 border border-content3 shadow-raise-sm` (+ layout classes) | `<Surface className="<layout classes>">` or `className={clsx(surfaceClasses(), "<layout classes>")}` |
| `surface-border` | Nested panel inside a card (`bg-content3 border border-content4`) | `surfaceClasses({level: 3, variant: "sunken"})` |
| `surface-border` | Text input (`bg-content1 border border-content4 … focus:border-primary`) | `bg-default-100 shadow-inset-sm rounded-md … focus:outline-none focus:ring-2 focus:ring-primary/40` (drop `border*` and `focus:border-*`) |
| `surface-border` | Small pill/button (`bg-content2 border border-content3`) | Remove `border border-content*`; add `shadow-raise-sm` if it has none |
| Intentional exception | Selected/active state that must stay outlined | Keep; use `border-primary…` (not flagged) |

- [ ] **Step 1: Fix `PlanningPokerLanding.tsx` (reference migration)**

Add the import next to the other `@/components/ui` imports:

```tsx
import {Surface} from "@/components/ui/Surface";
```

Replace the page wrapper opening tag:

```tsx
        <div className="min-h-full bg-content1">
```

with:

```tsx
        <div className="min-h-full">
```

Replace the CTA container:

```tsx
            <div className="p-4 sm:p-5 rounded-2xl bg-content2 border border-content3 shadow-raise-sm flex flex-col sm:flex-row sm:items-center gap-4">
```

with:

```tsx
            <Surface className="p-4 sm:p-5 flex flex-col sm:flex-row sm:items-center gap-4">
```

and its matching closing `</div>` (right after the `Start Planning Poker` `</Button>`) with `</Surface>`.

Replace the Recent Sessions container:

```tsx
            <div className="p-4 sm:p-5 rounded-2xl bg-content2 border border-content3 shadow-raise-sm">
```

with:

```tsx
            <Surface as="section" className="p-4 sm:p-5">
```

and its matching closing `</div>` with `</Surface>`.

Leave the table's `border-b border-content3` row dividers as they are (side borders inside one surface are allowed by STYLE.md §5.2).

- [ ] **Step 2: Fix `room-constants.ts`**

Change:

```ts
export const FULL_PAGE_CENTER = "min-h-full bg-content1 flex items-center justify-center";
```

to:

```ts
export const FULL_PAGE_CENTER = "min-h-full flex items-center justify-center";
```

- [ ] **Step 3: Fix the remaining page canvases**

Apply the `canvas-content1` rule (drop `bg-content1` only) at:
- `admin/layout.tsx:11`: `"min-h-full bg-content1 w-full"` → `"min-h-full w-full"`
- `profiles/[id]/page.tsx:15` and `:25`: remove `bg-content1 ` from both class strings
- `auth-gate/page.tsx:49`: `'min-h-full bg-content1 flex items-center justify-center'` → `'min-h-full flex items-center justify-center'`
- `planning-poker/new/CreateRoomForm.tsx:89`: `"min-h-full bg-content1"` → `"min-h-full"`
- `planning-poker/[roomId]/RoomClient.tsx:91`: `"h-full bg-content1 flex flex-col overflow-hidden"` → `"h-full flex flex-col overflow-hidden"`

- [ ] **Step 4: Fix every remaining `surface-border` finding using the rules table**

Run: `npm run lint:design`
For each reported `file:line`, open the line, classify it with the table above, and apply the replacement. Re-run after each file.

- [ ] **Step 5: Remove the redundant chrome border in `LayoutShell.tsx`**

Change the `<aside>` class string from:

```tsx
                    className={`hidden md:block shrink-0 bg-content1 border-r border-content3/50 py-4
```

to:

```tsx
                    className={`hidden md:block shrink-0 bg-content1 shadow-raise-sm py-4
```

(Chrome `content1` now differs from the `background` canvas, so the side border is redundant per STYLE.md §5.1.)

- [ ] **Step 6: Verify linter, types and lint are clean**

Run: `npm run lint:design`
Expected: `✔ design-system lint passed`

Run: `npx tsc --noEmit`
Expected: no output, exit code 0.

Run: `npm run lint`
Expected: no errors.

- [ ] **Step 7: Visual check in light and dark**

Start the stack (`cd Overflow.AppHost && dotnet run`, then `cd webapp && npm run dev`). In the built-in browser, open `http://localhost:3000/` and `/planning-poker/new`, `/profiles/<your id>`, `/admin/users` (as admin). Toggle the theme. Confirm: cards are visibly lighter than the canvas in light mode, there are no outlines on cards, chrome (top nav, left sidebar) reads as a separate layer, and dark mode looks unchanged apart from removed borders. Take before/after screenshots of `/` in both themes for the PR description.

- [ ] **Step 8: Commit**

```bash
git add webapp/src
git commit -m "fix(webapp): remove redundant card borders and content1 page canvases"
```

---

### Task 7: Run design checks in CI

**Files:**
- Modify: `.github/workflows/ci-cd.yml` (job `build-and-test`, after the `🧪 Run tests` step)

- [ ] **Step 1: Add the webapp steps**

Insert after the `🧪 Run tests` step (same indentation as the other steps):

```yaml
      - name: ⚙️ Setup Node
        uses: actions/setup-node@v6
        with:
          node-version: '26'
          cache: npm
          cache-dependency-path: webapp/package-lock.json

      - name: 📦 Install webapp dependencies
        working-directory: ./webapp
        run: npm ci

      - name: 🧪 Webapp unit tests
        working-directory: ./webapp
        run: npm test

      - name: 🎨 Design-system lint
        working-directory: ./webapp
        run: npm run lint:design
```

- [ ] **Step 2: Validate the workflow syntax locally**

Run: `npx --yes yaml-lint .github/workflows/ci-cd.yml` (or `python3 -c "import yaml,sys; yaml.safe_load(open('.github/workflows/ci-cd.yml'))"`)
Expected: no errors.

- [ ] **Step 3: Commit**

```bash
git add .github/workflows/ci-cd.yml
git commit -m "ci: run webapp unit tests and design-system lint"
```

---

### Task 8: Document the new primitives

**Files:**
- Modify: `webapp/STYLE.md` (§1.2 table and a new §1.6)
- Modify: `CLAUDE.md` (Webapp → Styling bullet)

- [ ] **Step 1: Update the §1.2 light hex column in `webapp/STYLE.md`**

In the "Four-Layer Stack" table, change the Light hex column to: background `#f4f4f5`, content1 `#fafafa`, content2 `#ffffff`, content3 `#e4e4e7`, content4 `#d4d4d8`.

- [ ] **Step 2: Append §1.6 to `webapp/STYLE.md` (after §1.5)**

```markdown
### 1.6 Use `Surface`, not hand-rolled card classes

`src/components/ui/Surface.tsx` encapsulates the tone + shadow pair and never adds a border.

```tsx
<Surface className="p-5">…</Surface>                         // level-2 raised card
<Surface level={3} variant="sunken">…</Surface>              // well/table inside a card
<Surface as="aside" level={1} variant="flat" rounded={false}> // chrome
className={clsx(surfaceClasses({interactive: true}), "p-4")}  // when you need classes only
```

`npm run lint:design` (also in CI) fails on `bg-content*` + neutral `border`, on `bg-content1`
page canvases, and on hex colours in markup. Suppress a deliberate exception with a
`design-lint-ignore` comment on the same or previous line.
```

- [ ] **Step 3: Update `CLAUDE.md`**

In the Webapp **Styling** bullet, append: `Cards use \`<Surface>\` / \`surfaceClasses()\`; \`npm run lint:design\` enforces the border/canvas/hex rules.`

- [ ] **Step 4: Commit**

```bash
git add webapp/STYLE.md CLAUDE.md
git commit -m "docs: document Surface primitive and design lint"
```

---

## Phase 0 Done When

- `npm test`, `npm run lint:design`, `npx tsc --noEmit`, `npm run lint` all pass locally (paste output in the PR).
- `dotnet test Overflow.slnx` still passes (no backend changes expected; run to confirm).
- Before/after screenshots of `/` (light + dark) are in the PR.
- CI green on the PR.
