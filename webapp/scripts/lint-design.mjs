#!/usr/bin/env node
/**
 * Design-system linter: enforces STYLE.md §1 (surface ladder), §3.4 (text contrast) and §5 (border policy).
 * Scans every string literal in src/**\/*.{ts,tsx}. Suppress a finding with a
 * `design-lint-ignore` comment on the same or the previous line.
 */
import {readdirSync, readFileSync, statSync} from "node:fs";
import path from "node:path";
import {fileURLToPath} from "node:url";

// Quoted strings may span lines only as JSX attribute values (preceded by `=`); elsewhere an
// apostrophe in JSX text could otherwise swallow following markup.
const STRING_LITERAL = /(?<==\s*)"((?:[^"\\]|\\.)*)"|(?<==\s*)'((?:[^'\\]|\\.)*)'|"((?:[^"\\\n]|\\.)*)"|'((?:[^'\\\n]|\\.)*)'|`((?:[^`\\]|\\.)*)`/g;
const HEX = /#(?:[0-9a-fA-F]{8}|[0-9a-fA-F]{6}|[0-9a-fA-F]{3})(?![\w-])/;
const CLASS_CALL = /\b(?:cn|clsx|twMerge|cx|classNames)\(/g;
const SURFACE_BG = /^bg-content[1-4](\/\d+)?$/;
const NEUTRAL_BORDER_COLOR = /^border-(content[1-4]|divider)(\/\d+)?$/;
const WEAK_TEXT = /^text-foreground-(300|400)$/;
const FULL_HEIGHT = new Set(["h-full", "min-h-full", "min-h-screen"]);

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
    if (unprefixed.some(t => WEAK_TEXT.test(t))) {
        found.push({rule: "weak-text", message: "text-foreground-300/400 fails AA contrast: use -500 on cards, -600 on the canvas (STYLE.md §3.4)"});
    }
    return found;
}

/** [start, end) of each outermost cn()/clsx()/… call, balancing parens and skipping string literals. */
function classCallSpans(source, literals) {
    const spans = [];
    let resume = 0;
    for (const m of source.matchAll(CLASS_CALL)) {
        if (m.index < resume) continue;
        let depth = 1;
        let i = m.index + m[0].length;
        while (i < source.length && depth > 0) {
            const lit = literals.find(l => l.index === i);
            if (lit) {
                i += lit.raw.length;
                continue;
            }
            const c = source[i++];
            if (c === "(") depth++;
            else if (c === ")") depth--;
        }
        spans.push([m.index, i]);
        resume = i;
    }
    return spans;
}

export function findViolations(source, relPath) {
    const p = relPath.split(/[\\/]/).join("/");
    const isTsx = p.endsWith(".tsx");
    const hexExempt = p.startsWith("src/lib/theme/");
    const lines = source.split("\n");
    const violations = [];

    const literals = [...source.matchAll(STRING_LITERAL)].map(m => ({
        index: m.index,
        raw: m[0],
        text: m[1] ?? m[2] ?? m[3] ?? m[4] ?? m[5] ?? "",
    }));
    const spans = classCallSpans(source, literals);

    // Literals inside one cn()/clsx() call describe the same element: lint them together.
    const groups = new Map();
    for (const lit of literals) {
        const span = spans.find(([from, to]) => lit.index >= from && lit.index < to);
        const key = span ? `span:${span[0]}` : `lit:${lit.index}`;
        if (!groups.has(key)) groups.set(key, {index: span ? span[0] : lit.index, texts: []});
        groups.get(key).texts.push(lit.text);
    }

    for (const {index, texts} of groups.values()) {
        const line = lineOf(source, index);
        if (isSuppressed(lines, line)) continue;
        const tokens = texts.join(" ").split(/[\s"'`]+/).filter(Boolean);
        for (const v of classRules(tokens)) violations.push({...v, line});
    }

    if (isTsx && !hexExempt) {
        for (const lit of literals) {
            const line = lineOf(source, lit.index);
            if (HEX.test(lit.text) && !isSuppressed(lines, line)) {
                violations.push({rule: "hex-color", message: "hex colour in markup: use a semantic token", line});
            }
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
