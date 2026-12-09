import {describe, expect, it} from "vitest";
import {
    adminModelsSchema,
    adminOverviewSchema,
    myChatStatsSchema,
    publicChatStatsSchema,
} from "./chat-stats";
import {parseStatsResponse} from "@/lib/stats/parse";
import {buildHeatmap} from "@/lib/stats/heatmap";
import {formatMs, formatPercent} from "@/lib/stats/format";
import publicStats from "./__fixtures__/stats-public.json";
import publicEmpty from "./__fixtures__/stats-public-empty.json";
import me from "./__fixtures__/stats-me.json";
import meEmpty from "./__fixtures__/stats-me-empty.json";
import overview from "./__fixtures__/stats-admin-overview.json";
import overviewEmpty from "./__fixtures__/stats-admin-overview-empty.json";
import models from "./__fixtures__/stats-admin-models.json";
import modelsEmpty from "./__fixtures__/stats-admin-models-empty.json";

// The fixtures are the raw JSON bodies produced by the real StatsService in
// tests/Overflow.StatsService.Tests (StatsEndToEndTests, regenerated on every backend test run).
// Numbers below are the hand-computed expectations asserted on the backend side.

describe("backend contract fixtures: strict parse (no silent zeros)", () => {
    it.each([
        ["public", publicStats, publicChatStatsSchema],
        ["public (empty)", publicEmpty, publicChatStatsSchema],
        ["me", me, myChatStatsSchema],
        ["me (empty)", meEmpty, myChatStatsSchema],
        ["admin overview", overview, adminOverviewSchema],
        ["admin overview (empty)", overviewEmpty, adminOverviewSchema],
        ["admin models", models, adminModelsSchema],
        ["admin models (empty)", modelsEmpty, adminModelsSchema],
    ] as const)("%s is accepted by parseStatsResponse", (_name, fixture, schema) => {
        const res = parseStatsResponse({data: fixture}, schema);
        expect(res.error).toBeUndefined();
        // zod strips unknown keys: if the backend adds/renames a field the UI would silently lose it
        expect(res.data).toEqual(fixture);
    });
});

describe("public fixture", () => {
    it("carries the key numbers", () => {
        const p = publicChatStatsSchema.parse(publicStats);
        expect(p).toMatchObject({days: 7, chats: 3, messages: 7});
        expect(p.topModels).toEqual([{modelId: "qwen3.5:4b", messages: 5}, {modelId: "qwen3:8b", messages: 3}]);
    });

    it("empty window is zeros and an empty list", () => {
        expect(publicChatStatsSchema.parse(publicEmpty)).toEqual({days: 7, chats: 0, messages: 0, topModels: []});
    });
});

describe("me fixture", () => {
    it("carries totals, favourite model and daily series", () => {
        const m = myChatStatsSchema.parse(me);
        expect(m.totals).toEqual({topics: 2, messages: 4, promptTokens: 177, completionTokens: 327, activeDays: 2});
        expect(m.favouriteModel).toBe("qwen3.5:4b");
        expect(m.daily).toEqual([{date: "2031-01-04", messages: 2}, {date: "2031-01-05", messages: 2}]);
    });

    it("the heatmap places the backend days on the right cells (UTC end date = backend 'today')", () => {
        const grid = buildHeatmap(myChatStatsSchema.parse(me).daily, "2031-01-05");
        const cells = new Map(grid.flat().flatMap(c => (c ? [[c.date, c] as const] : [])));
        expect(cells.get("2031-01-05")).toMatchObject({messages: 2, level: 4});
        expect(cells.get("2031-01-04")).toMatchObject({messages: 2, level: 4});
        expect(cells.get("2031-01-03")).toMatchObject({messages: 0, level: 0});
        expect([...cells.values()].reduce((s, c) => s + c.messages, 0)).toBe(4);
    });

    it("a user without data has a null favourite model and no daily entries", () => {
        const m = myChatStatsSchema.parse(meEmpty);
        expect(m.favouriteModel).toBeNull();
        expect(m.daily).toEqual([]);
        expect(m.totals.messages).toBe(0);
    });
});

describe("admin overview fixture", () => {
    const o = adminOverviewSchema.parse(overview);
    const day = (date: string) => o.daily.find(d => d.date === date)!;

    it("is a zero-filled 30-day series ending on the pinned 'today'", () => {
        expect(o.days).toBe(30);
        expect(o.daily).toHaveLength(30);
        expect(o.daily[0].date).toBe("2030-12-07");
        expect(o.daily.at(-1)!.date).toBe("2031-01-05");
    });

    it("carries the key numbers", () => {
        expect(day("2031-01-05")).toEqual({date: "2031-01-05", activeUsers: 2, messages: 3, topicsCreated: 2, promptTokens: 177, completionTokens: 325});
        expect(day("2031-01-04")).toMatchObject({activeUsers: 2, messages: 3, topicsCreated: 1});
        expect(day("2031-01-02")).toMatchObject({activeUsers: 0, messages: 0});
        expect(o.totalMessages).toBe(o.daily.reduce((s, d) => s + d.messages, 0));
        expect([o.totalMessages, o.totalTopics, o.totalTokens]).toEqual([8, 4, 676]);
        expect(o.modelShare).toEqual([{modelId: "qwen3.5:4b", messages: 6}, {modelId: "qwen3:8b", messages: 3}]);
    });

    it("empty overview keeps the zero-filled series", () => {
        const e = adminOverviewSchema.parse(overviewEmpty);
        expect(e.daily).toHaveLength(7);
        expect(e.totalTokens).toBe(0);
        expect(e.modelShare).toEqual([]);
    });
});

describe("admin models fixture", () => {
    const [a, b] = adminModelsSchema.parse(models);

    it("carries counts, tokens and ratings", () => {
        expect(a).toMatchObject({modelId: "qwen3.5:4b", replies: 6, completed: 4, stopped: 2, failed: 1,
            promptTokens: 199, completionTokens: 349, up: 3, down: 1, thumbsUpShare: 0.75});
        expect(b).toMatchObject({modelId: "qwen3:8b", replies: 3, completed: 3, stopped: 0, failed: 1,
            promptTokens: 53, completionTokens: 75, up: 0, down: 1, thumbsUpShare: 0});
    });

    it("latency and TTFT are milliseconds and shares are 0..1 fractions", () => {
        expect([a.latencyP50Ms, a.latencyP95Ms, a.ttftP50Ms, a.ttftP95Ms]).toEqual([1000, 4000, 250, 2000]);
        expect([b.latencyP50Ms, b.latencyP95Ms, b.ttftP50Ms, b.ttftP95Ms]).toEqual([500, 15000, 250, 4000]);
        expect(a.failedShare).toBeCloseTo(1 / 7, 9);
        expect(a.stoppedShare).toBeCloseTo(2 / 7, 9);
        expect(b.failedShare).toBe(0.25);
    });

    it("the formatters turn those units into the figures the admin table shows", () => {
        expect(formatMs(a.latencyP50Ms)).toBe("1 s");
        expect(formatMs(a.latencyP95Ms)).toBe("4 s");
        expect(formatMs(a.ttftP50Ms)).toBe("250 ms");
        expect(formatMs(b.latencyP95Ms)).toBe("15 s");
        expect(formatPercent(a.failedShare)).toBe("14%");
        expect(formatPercent(a.stoppedShare)).toBe("29%");
        expect(formatPercent(a.thumbsUpShare)).toBe("75%");
        expect(formatPercent(b.thumbsUpShare)).toBe("0%"); // a real 0%, distinct from "no ratings" (null -> "—")
    });

    it("an empty list parses to an empty array", () => {
        expect(adminModelsSchema.parse(modelsEmpty)).toEqual([]);
    });
});
