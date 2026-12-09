import {z} from "zod";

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
});
export type SendMessageInput = z.infer<typeof sendMessageSchema>;

export const regenerateSchema = z.object({
    modelId: z.string().min(1).nullish(),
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

export type ChatStreamEvent =
    | {type: "start"; userMessageId: string; assistantMessageId: string; modelId: string}
    | {type: "delta"; text: string}
    | {type: "done"; usage: {promptTokens: number; completionTokens: number; estimated: boolean}; latencyMs: number; ttftMs: number | null}
    | {type: "error"; code: string; message: string};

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
        default:
            return null;
    }
}
