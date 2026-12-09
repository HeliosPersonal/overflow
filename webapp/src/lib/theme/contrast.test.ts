import {readFileSync} from "node:fs";
import path from "node:path";
import {describe, expect, it} from "vitest";
import {contrastRatio} from "./contrast";
import {darkTheme, lightTheme} from "./colors";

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

describe("dark accent text", () => {
    // `.dark .text-primary` (globals.css) maps accent text to primary-300 so links pass AA on chrome and cards.
    it.each([["chrome", darkTheme.content1.DEFAULT], ["card", darkTheme.content2.DEFAULT]])(
        "primary-300 passes AA on %s",
        (_lvl, bg) => {
            expect(contrastRatio(darkTheme.primary[300], bg)).toBeGreaterThanOrEqual(4.5);
        },
    );
});

describe.each(THEMES)("%s accent colours (button fill + text)", (_name, t) => {
    const h = hosts(t);
    const accents = {secondary: t.secondary, danger: t.danger, success: t.success, warning: t.warning};

    it.each(Object.entries(accents))("%s foreground on its DEFAULT fill passes AA", (_n, a) => {
        expect(contrastRatio(a.foreground, a.DEFAULT)).toBeGreaterThanOrEqual(4.5);
    });

    it.each(Object.entries(accents))("%s DEFAULT as text passes AA on canvas, chrome and card", (_n, a) => {
        for (const bg of [h.canvas, h.chrome, h.card]) {
            expect(contrastRatio(a.DEFAULT, bg)).toBeGreaterThanOrEqual(4.5);
        }
    });
});

describe.each(THEMES)("%s code highlighting (globals.css .hljs-* on content3)", (name, t) => {
    const css = readFileSync(path.join(__dirname, "../../app/globals.css"), "utf8");
    const rules = [...css.matchAll(/^(\.dark )?(\.[^{]*?hljs[^{]*)\{\s*color:\s*var\(--([a-z]+)-?(\d+)?\)/gm)];
    it("finds the highlight rules", () => {
        expect(rules.length).toBeGreaterThan(10);
    });

    it("every token colour passes AA on the code-block fill", () => {
        // Dark rules override light ones, so only the rules that apply in this theme count.
        const norm = (sel: string) => sel.replace(/\.dark /g, "").trim();
        const overridden = new Set(rules.filter(r => r[1]).map(r => norm(r[2])));
        const applying = name === "dark"
            ? rules.filter(r => r[1] || !overridden.has(norm(r[2])))
            : rules.filter(r => !r[1]);
        const palette = t as unknown as Record<string, Record<string, string>>;
        for (const [, , selector, family, shade] of applying) {
            const colour = palette[family]?.[shade];
            expect(colour, `${selector} -> ${family}-${shade}`).toBeDefined();
            expect(contrastRatio(colour, t.content3.DEFAULT), `${selector} -> ${family}-${shade}`).toBeGreaterThanOrEqual(4.5);
        }
    });
});
