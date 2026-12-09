import type {NextRequest} from "next/server";
import {context, propagation} from "@opentelemetry/api";
import {auth} from "@/auth";
import {createLogger} from "@/lib/logger";
import {buildClientHeaders, jsonError} from "@/lib/chat/proxy-helpers";

const logger = createLogger("chat-stream-proxy");

/**
 * Forwards a chat SSE request to the gateway with the session JWT and pipes the upstream body back
 * unbuffered. `req.signal` is forwarded so a browser abort (Stop button, tab close) cancels the
 * upstream request — ChatService then finalises the message as `stopped`.
 */
export async function proxyChatStream(req: NextRequest, backendPath: string, body: unknown): Promise<Response> {
    const apiUrl = process.env.API_URL;
    if (!apiUrl) return jsonError(500, "misconfigured", "API_URL is not configured.");

    let token: string | undefined;
    try {
        token = (await auth())?.accessToken;
    } catch (e) {
        logger.warn({err: e}, "Failed to read session (stale cookie?)");
    }
    if (!token) return jsonError(401, "unauthenticated", "You must be logged in to do that.");

    const traceCarrier: Record<string, string> = {};
    propagation.inject(context.active(), traceCarrier);

    let upstream: Response;
    try {
        upstream = await fetch(apiUrl + backendPath, {
            method: "POST",
            headers: {
                "Content-Type": "application/json",
                Accept: "text/event-stream",
                Authorization: `Bearer ${token}`,
                ...traceCarrier,
            },
            body: JSON.stringify(body),
            signal: req.signal,
            cache: "no-store",
        });
    } catch (e) {
        if (req.signal.aborted) return new Response(null, {status: 499});
        logger.warn({err: e, backendPath}, "Chat upstream unreachable");
        return jsonError(503, "backend_unavailable", "Backend unavailable. Please try again later.");
    }

    return new Response(upstream.body, {status: upstream.status, headers: buildClientHeaders(upstream.headers)});
}
