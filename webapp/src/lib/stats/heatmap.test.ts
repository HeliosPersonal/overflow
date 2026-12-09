import {describe, expect, it} from "vitest";
import {buildHeatmap} from "./heatmap";

// 2026-12-09 is a Wednesday (getUTCDay() === 3).
const END = "2026-12-09";

describe("buildHeatmap", () => {
    it("builds `weeks` columns of 7 cells, Sunday first", () => {
        const grid = buildHeatmap([], END, 2);
        expect(grid).toHaveLength(2);
        expect(grid.every(col => col.length === 7)).toBe(true);
        expect(grid[0][0]?.date).toBe("2026-11-29"); // Sunday
    });

    it("ends on the end date and pads the rest of the last week with null", () => {
        const last = buildHeatmap([], END, 2)[1];
        expect(last[3]?.date).toBe(END);
        expect(last.slice(4)).toEqual([null, null, null]);
    });

    it("scales levels against the busiest day, zero stays level 0", () => {
        const grid = buildHeatmap(
            [{date: "2026-12-09", messages: 10}, {date: "2026-12-08", messages: 1}, {date: "2026-12-07", messages: 5}],
            END, 2,
        );
        const byDate = new Map(grid.flat().flatMap(c => (c ? [[c.date, c] as const] : [])));
        expect(byDate.get("2026-12-09")).toMatchObject({messages: 10, level: 4});
        expect(byDate.get("2026-12-08")).toMatchObject({messages: 1, level: 1});
        expect(byDate.get("2026-12-07")).toMatchObject({messages: 5, level: 2});
        expect(byDate.get("2026-12-06")).toMatchObject({messages: 0, level: 0});
    });

    it("defaults to 53 weeks", () => {
        expect(buildHeatmap([], END)).toHaveLength(53);
    });
});
