import type {NextRequest} from "next/server";
import {proxyChatStream} from "@/lib/chat/stream-proxy";
import {jsonError} from "@/lib/chat/proxy-helpers";
import {guidSchema, regenerateSchema} from "@/lib/schemas/chat";

export const runtime = "nodejs";
export const dynamic = "force-dynamic";

export async function POST(
    req: NextRequest,
    ctx: {params: Promise<{topicId: string; userMessageId: string}>},
) {
    const {topicId, userMessageId} = await ctx.params;
    if (!guidSchema.safeParse(topicId).success) return jsonError(404, "topic_not_found", "Topic not found.");
    if (!guidSchema.safeParse(userMessageId).success) return jsonError(404, "message_not_found", "Message not found.");

    const parsed = regenerateSchema.safeParse(await req.json().catch(() => ({})));
    if (!parsed.success) return jsonError(400, "validation", parsed.error.issues[0]?.message ?? "Invalid request.");

    return proxyChatStream(
        req,
        `/chats/topics/${topicId}/messages/${userMessageId}/regenerate`,
        {modelId: parsed.data.modelId ?? null, webSearch: parsed.data.webSearch === true},
    );
}
