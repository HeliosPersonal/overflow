import {describe, expect, it} from "vitest";
import {themeCss} from "./css";

function block(selector: string): string {
    const start = themeCss.indexOf(selector);
    const end = themeCss.indexOf("}", start);
    return themeCss.slice(start, end);
}

describe("themeCss HeroUI surfaces", () => {
    it("light: HeroUI cards/overlays are white so they separate from the grey canvas", () => {
        const light = block(":root,.light{");
        expect(light).toContain("--background:#f4f4f5");
        expect(light).toContain("--surface:#ffffff");
        expect(light).toContain("--overlay:#ffffff");
    });

    it("dark: HeroUI surface stays content1", () => {
        const dark = block(".dark{");
        expect(dark).toContain("--surface:#18181b");
        expect(dark).toContain("--overlay:#18181b");
    });
});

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
