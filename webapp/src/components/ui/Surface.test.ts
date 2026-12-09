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

    it("accepts a custom radius class", () => {
        expect(surfaceClasses({rounded: "rounded-lg"})).toBe("bg-content2 shadow-raise-sm rounded-lg");
    });

    it("never emits a border class", () => {
        for (const level of [1, 2, 3] as const) {
            for (const variant of ["raised", "sunken", "flat"] as const) {
                expect(surfaceClasses({level, variant})).not.toMatch(/\bborder\b/);
            }
        }
    });
});
