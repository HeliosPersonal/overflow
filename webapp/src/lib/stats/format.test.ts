import {describe, expect, it} from "vitest";
import {formatCompact, formatMs, formatPercent} from "./format";

describe("format helpers", () => {
    it("compacts big numbers", () => {
        expect(formatCompact(0)).toBe("0");
        expect(formatCompact(950)).toBe("950");
        expect(formatCompact(1234)).toBe("1.2K");
        expect(formatCompact(2_500_000)).toBe("2.5M");
    });

    it("formats milliseconds", () => {
        expect(formatMs(null)).toBe("—");
        expect(formatMs(820.4)).toBe("820 ms");
        expect(formatMs(1500)).toBe("1.5 s");
        expect(formatMs(65_000)).toBe("65 s");
    });

    it("formats shares as percentages", () => {
        expect(formatPercent(null)).toBe("—");
        expect(formatPercent(0.1428)).toBe("14%");
        expect(formatPercent(1)).toBe("100%");
    });
});
