import {z} from "zod";

const isoDate = z.string().regex(/^\d{4}-\d{2}-\d{2}$/);

export const dailyCountSchema = z.object({date: isoDate, messages: z.number()});

export const myChatStatsSchema = z.object({
    days: z.number(),
    totals: z.object({
        topics: z.number(),
        messages: z.number(),
        promptTokens: z.number(),
        completionTokens: z.number(),
        activeDays: z.number(),
    }),
    favouriteModel: z.string().nullable(),
    daily: z.array(dailyCountSchema),
});

export const modelShareSchema = z.object({modelId: z.string(), messages: z.number()});

export const publicChatStatsSchema = z.object({
    days: z.number(),
    chats: z.number(),
    messages: z.number(),
    topModels: z.array(modelShareSchema),
});

export const adminOverviewSchema = z.object({
    days: z.number(),
    daily: z.array(z.object({
        date: isoDate,
        activeUsers: z.number(),
        messages: z.number(),
        topicsCreated: z.number(),
        promptTokens: z.number(),
        completionTokens: z.number(),
    })),
    modelShare: z.array(modelShareSchema),
    totalMessages: z.number(),
    totalTopics: z.number(),
    totalTokens: z.number(),
});

export const modelSummarySchema = z.object({
    modelId: z.string(),
    replies: z.number(),
    completed: z.number(),
    stopped: z.number(),
    failed: z.number(),
    failedShare: z.number().nullable(),
    stoppedShare: z.number().nullable(),
    promptTokens: z.number(),
    completionTokens: z.number(),
    latencyP50Ms: z.number().nullable(),
    latencyP95Ms: z.number().nullable(),
    ttftP50Ms: z.number().nullable(),
    ttftP95Ms: z.number().nullable(),
    up: z.number(),
    down: z.number(),
    thumbsUpShare: z.number().nullable(),
});

export const adminModelsSchema = z.array(modelSummarySchema);

export type DailyCount = z.infer<typeof dailyCountSchema>;
export type MyChatStats = z.infer<typeof myChatStatsSchema>;
export type ModelShare = z.infer<typeof modelShareSchema>;
export type PublicChatStats = z.infer<typeof publicChatStatsSchema>;
export type AdminOverview = z.infer<typeof adminOverviewSchema>;
export type ModelSummary = z.infer<typeof modelSummarySchema>;
