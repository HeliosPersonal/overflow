import {describe, expect, it} from "vitest";
import {findViolations} from "./lint-design.mjs";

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

    it("sees classes split across cn()/clsx() string arguments", () => {
        const src = `<div className={cn("bg-content2 border", "border-content3 p-4")}/>`;
        expect(findViolations(src, tsx).map(v => v.rule)).toEqual(["surface-border"]);
    });

    it("sees conditional classes inside clsx()", () => {
        const src = `<div className={clsx("min-h-full", open && "bg-content1")}/>`;
        expect(findViolations(src, tsx).map(v => v.rule)).toEqual(["canvas-content1"]);
    });

    it("sees quoted literals nested in a template ${} expression", () => {
        const src = "<div className={`min-h-full ${dark ? \"bg-content1\" : \"\"}`}/>";
        expect(findViolations(src, tsx).map(v => v.rule)).toEqual(["canvas-content1"]);
    });

    it("honours design-lint-ignore above a multi-line cn() call", () => {
        const src = `// design-lint-ignore\ncn(\n  "min-h-full",\n  "bg-content1",\n)`;
        expect(findViolations(src, tsx)).toEqual([]);
    });

    it("does not treat anchor hrefs that look like short hex as colours", () => {
        expect(findViolations(`<a href="#add-item"/>`, tsx)).toEqual([]);
    });

    it("scans multi-line double-quoted JSX attribute strings", () => {
        const src = `<div className="bg-content2\n  border border-content3 p-4"/>`;
        const v = findViolations(src, tsx);
        expect(v.map(x => x.rule)).toEqual(["surface-border"]);
        expect(v[0].line).toBe(1);
    });

    it("scans multi-line single-quoted JSX attribute strings", () => {
        const src = `const a = 1;\n<div className='bg-content2\n  border border-content3'/>`;
        const v = findViolations(src, tsx);
        expect(v.map(x => x.rule)).toEqual(["surface-border"]);
        expect(v[0].line).toBe(2);
    });

    it("apostrophes in JSX text do not swallow following markup", () => {
        const src = `<p>don't</p>\n<div className="bg-content2 border border-content3"/>\n<p>it's</p>`;
        const v = findViolations(src, tsx);
        expect(v.map(x => x.line)).toEqual([2]);
    });
});

describe("weak-text", () => {
    it("flags text-foreground-400 and -300", () => {
        const v = findViolations('const a = "text-sm text-foreground-400";', "src/x.tsx");
        expect(v.map(x => x.rule)).toEqual(["weak-text"]);
        expect(findViolations('const a = "text-foreground-300";', "src/x.tsx")).toHaveLength(1);
    });

    it("allows -500 and above, variant-prefixed tokens, and ignore comments", () => {
        expect(findViolations('const a = "text-foreground-500 text-foreground-600";', "src/x.tsx")).toHaveLength(0);
        expect(findViolations('const a = "hover:text-foreground-400";', "src/x.tsx")).toHaveLength(0);
        expect(findViolations('// design-lint-ignore: disabled\nconst a = "text-foreground-400";', "src/x.tsx")).toHaveLength(0);
    });
});
