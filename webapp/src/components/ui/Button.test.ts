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
