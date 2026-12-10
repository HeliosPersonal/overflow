import {describe, expect, it} from "vitest";
import {
    addDays, calendarDaysAgo, dateInZone, formatDate, formatDateTime, isValidZone, resolveZone, startOfDayInZone, todayInZone,
} from "@/lib/time/zone";

describe("zone resolution", () => {
    it("prefers the saved zone, then the browser, then UTC", () => {
        expect(resolveZone("Asia/Tokyo", "Europe/Kyiv")).toBe("Asia/Tokyo");
        expect(resolveZone(null, "Europe/Kyiv")).toBe("Europe/Kyiv");
        expect(resolveZone("Mars/Base", "nope")).toBe("UTC");
        expect(resolveZone(undefined, undefined)).toBe("UTC");
    });

    it("validates ids", () => {
        expect(isValidZone("Europe/Kyiv")).toBe(true);
        expect(isValidZone("Not/AZone")).toBe(false);
        expect(isValidZone("")).toBe(false);
    });
});

describe("calendar days", () => {
    // 22:24 UTC on 9 Dec 2026 is 00:24 on 10 Dec in Kyiv: the original bug.
    const instant = new Date("2026-12-09T22:24:00Z");

    it("todayInZone follows the zone, not UTC", () => {
        expect(todayInZone("UTC", instant)).toBe("2026-12-09");
        expect(todayInZone("Europe/Kyiv", instant)).toBe("2026-12-10");
        expect(todayInZone("America/New_York", instant)).toBe("2026-12-09");
        expect(todayInZone("Asia/Kolkata", new Date("2026-12-09T18:30:00Z"))).toBe("2026-12-10");
    });

    it("startOfDayInZone returns the local midnight instant", () => {
        expect(startOfDayInZone("2026-12-10", "Europe/Kyiv").toISOString()).toBe("2026-12-09T22:00:00.000Z");
        expect(startOfDayInZone("2026-12-10", "UTC").toISOString()).toBe("2026-12-10T00:00:00.000Z");
        expect(startOfDayInZone("2026-12-10", "Asia/Kolkata").toISOString()).toBe("2026-12-09T18:30:00.000Z");
        // DST: Kyiv is UTC+3 in July.
        expect(startOfDayInZone("2026-07-01", "Europe/Kyiv").toISOString()).toBe("2026-06-30T21:00:00.000Z");
    });

    it("addDays crosses month boundaries", () => {
        expect(addDays("2026-12-10", -10)).toBe("2026-11-30");
        expect(addDays("2026-12-31", 1)).toBe("2027-01-01");
    });

    it("calendarDaysAgo counts local days", () => {
        const msg = new Date("2026-12-09T21:30:00Z"); // 23:30 on 9 Dec in Kyiv
        expect(calendarDaysAgo(msg, instant, "Europe/Kyiv")).toBe(1);
        expect(calendarDaysAgo(msg, instant, "UTC")).toBe(0);
    });

    it("dateInZone is stable around midnight", () => {
        expect(dateInZone(new Date("2026-12-09T21:59:59Z"), "Europe/Kyiv")).toBe("2026-12-09");
        expect(dateInZone(new Date("2026-12-09T22:00:00Z"), "Europe/Kyiv")).toBe("2026-12-10");
    });
});

describe("formatting", () => {
    it("formats dates and times in the zone", () => {
        expect(formatDate("2026-12-09T22:24:00Z", "Europe/Kyiv")).toBe("10/12/2026");
        expect(formatDate("2026-12-09T22:24:00Z", "UTC")).toBe("09/12/2026");
        expect(formatDateTime("2026-12-09T22:24:00Z", "Europe/Kyiv")).toBe("10/12/2026, 00:24");
    });
});
