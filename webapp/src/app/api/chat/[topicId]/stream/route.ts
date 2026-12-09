import type {NextRequest} from "next/server";
import {proxyChatStream} from "@/lib/chat/stream-proxy";
import {jsonError} from "@/lib/chat/proxy-helpers";
import {guidSchema, sendMessageSchema} from "@/lib/schemas/chat";

export const runtime = "nodejs";
export const dynamic = "force-dynamic";

export async function POST(req: NextRequest, ctx: {params: Promise<{topicId: string}>}) {
    const {topicId} = await ctx.params;
    if (!guidSchema.safeParse(topicId).success) return jsonError(404, "topic_not_found", "Topic not found.");

    const parsed = sendMessageSchema.safeParse(await req.json().catch(() => null));
    if (!parsed.success) return jsonError(400, "validation", parsed.error.issues[0]?.message ?? "Invalid request.");

    return proxyChatStream(req, `/chats/topics/${topicId}/messages`, parsed.data);
}
