import {z} from "zod";
import type {ChatSource} from "@/lib/types/chat";

export const MAX_MESSAGE_CHARS = 16_000;
export const MAX_TITLE_CHARS = 120;

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
export const guidSchema = z.string().regex(GUID, "Invalid id");

// ── Requests ──────────────────────────────────────────────────────────────
export const sendMessageSchema = z.object({
    content: z.string().trim()
        .min(1, "Message cannot be empty")
        .max(MAX_MESSAGE_CHARS, `Message is too long (max ${MAX_MESSAGE_CHARS} characters)`),
    modelId: z.string().min(1, "Choose a model"),
    webSearch: z.boolean().optional(),
});
export type SendMessageInput = z.infer<typeof sendMessageSchema>;

export const regenerateSchema = z.object({
    modelId: z.string().min(1).nullish(),
    webSearch: z.boolean().nullish(),
});
export type RegenerateInput = z.infer<typeof regenerateSchema>;

export const renameTopicSchema = z.object({
    title: z.string().trim().min(1, "Title cannot be empty").max(MAX_TITLE_CHARS, `Title is too long (max ${MAX_TITLE_CHARS})`),
});

// ── SSE events (spec §3.3) ────────────────────────────────────────────────
const startData = z.object({userMessageId: guidSchema, assistantMessageId: guidSchema, modelId: z.string()});
const deltaData = z.object({text: z.string()});
const doneData = z.object({
    usage: z.object({promptTokens: z.number(), completionTokens: z.number(), estimated: z.boolean()}),
    latencyMs: z.number(),
    ttftMs: z.number().nullish(),
});
const errorData = z.object({code: z.string(), message: z.string()});
/** Only http(s) links are ever rendered as hrefs (blocks javascript:, data: …). */
const sourceData = z.object({
    title: z.string(),
    url: z.string().regex(/^https?:\/\//i),
    snippet: z.string(),
});
const toolStartData = z.object({id: z.string(), name: z.string(), query: z.string()});
const toolEndData = z.object({id: z.string(), sources: z.array(sourceData), failed: z.boolean()});

export type ChatStreamEvent =
    | {type: "start"; userMessageId: string; assistantMessageId: string; modelId: string}
    | {type: "delta"; text: string}
    | {type: "done"; usage: {promptTokens: number; completionTokens: number; estimated: boolean}; latencyMs: number; ttftMs: number | null}
    | {type: "error"; code: string; message: string}
    | {type: "toolStart"; id: string; name: string; query: string}
    | {type: "toolEnd"; id: string; sources: ChatSource[]; failed: boolean};

/** Validates one SSE frame; unknown events, malformed JSON and wrong shapes return `null`. */
export function parseChatStreamEvent(event: string, data: string): ChatStreamEvent | null {
    let json: unknown;
    try {
        json = JSON.parse(data);
    } catch {
        return null;
    }

    switch (event) {
        case "start": {
            const r = startData.safeParse(json);
            return r.success ? {type: "start", ...r.data} : null;
        }
        case "delta": {
            const r = deltaData.safeParse(json);
            return r.success ? {type: "delta", text: r.data.text} : null;
        }
        case "done": {
            const r = doneData.safeParse(json);
            return r.success
                ? {type: "done", usage: r.data.usage, latencyMs: r.data.latencyMs, ttftMs: r.data.ttftMs ?? null}
                : null;
        }
        case "error": {
            const r = errorData.safeParse(json);
            return r.success ? {type: "error", ...r.data} : null;
        }
        case "tool_start": {
            const r = toolStartData.safeParse(json);
            return r.success ? {type: "toolStart", ...r.data} : null;
        }
        case "tool_end": {
            const r = toolEndData.safeParse(json);
            return r.success ? {type: "toolEnd", ...r.data} : null;
        }
        default:
            return null;
    }
}
