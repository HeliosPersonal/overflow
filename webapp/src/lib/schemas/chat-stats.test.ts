import {describe, expect, it} from "vitest";
import {
    adminModelsSchema,
    adminOverviewSchema,
    myChatStatsSchema,
    publicChatStatsSchema,
} from "./chat-stats";

describe("chat stats schemas", () => {
    it("parses /stats/me including a null favourite model", () => {
        const parsed = myChatStatsSchema.parse({
            days: 365,
            totals: {topics: 1, messages: 2, promptTokens: 30, completionTokens: 40, activeDays: 1},
            favouriteModel: null,
            daily: [{date: "2031-01-05", messages: 2}],
        });
        expect(parsed.favouriteModel).toBeNull();
        expect(parsed.daily[0].messages).toBe(2);
    });

    it("rejects a malformed date", () => {
        const result = myChatStatsSchema.safeParse({
            days: 1,
            totals: {topics: 0, messages: 0, promptTokens: 0, completionTokens: 0, activeDays: 0},
            favouriteModel: null,
            daily: [{date: "05/01/2031", messages: 2}],
        });
        expect(result.success).toBe(false);
    });

    it("parses the public aggregate", () => {
        const parsed = publicChatStatsSchema.parse({
            days: 7, chats: 3, messages: 9, topModels: [{modelId: "qwen3.5:4b", messages: 9}],
        });
        expect(parsed.topModels[0].modelId).toBe("qwen3.5:4b");
    });

    it("parses the admin overview", () => {
        const parsed = adminOverviewSchema.parse({
            days: 1,
            daily: [{date: "2031-01-05", activeUsers: 1, messages: 2, topicsCreated: 1, promptTokens: 3, completionTokens: 4}],
            modelShare: [{modelId: "a", messages: 2}],
            totalMessages: 2, totalTopics: 1, totalTokens: 7,
        });
        expect(parsed.totalTokens).toBe(7);
    });

    it("parses admin models with nullable percentiles", () => {
        const parsed = adminModelsSchema.parse([{
            modelId: "a", replies: 0, completed: 0, stopped: 0, failed: 0,
            failedShare: null, stoppedShare: null, promptTokens: 0, completionTokens: 0,
            latencyP50Ms: null, latencyP95Ms: null, ttftP50Ms: null, ttftP95Ms: null,
            up: 0, down: 0, thumbsUpShare: null,
        }]);
        expect(parsed[0].latencyP50Ms).toBeNull();
    });
});
