export type ChatErrorKind =
    | "guest" | "unauthenticated" | "notFound" | "busy" | "rateLimited" | "validation" | "network" | "server";

export type ChatErrorInfo = {
    kind: ChatErrorKind;
    title: string;
    description: string;
    status?: number;
    code?: string;
    retryAfterSeconds?: number;
};

export function parseRetryAfter(value: string | null | undefined): number | undefined {
    if (!value) return undefined;
    const n = Number.parseInt(value, 10);
    return Number.isFinite(n) ? Math.max(1, n) : undefined;
}

const plural = (n: number, unit: string) => `${n} ${unit}${n === 1 ? "" : "s"}`;

export function formatRetryAfter(seconds: number): string {
    if (seconds < 60) return plural(Math.max(1, Math.ceil(seconds)), "second");
    if (seconds < 3600) return plural(Math.ceil(seconds / 60), "minute");
    return plural(Math.ceil(seconds / 3600), "hour");
}

function bodyField(body: unknown, field: "code" | "message"): string | undefined {
    if (typeof body === "object" && body !== null && field in body) {
        const v = (body as Record<string, unknown>)[field];
        return typeof v === "string" && v.length > 0 ? v : undefined;
    }
    return undefined;
}

/** Maps a failed pre-stream HTTP response (or a missing status = network failure) to UI-ready copy. */
export function mapChatError(input: {status?: number; body?: unknown; retryAfter?: string | null}): ChatErrorInfo {
    const {status, body} = input;
    const code = bodyField(body, "code");
    const base = {status, code};

    if (status === undefined) {
        return {kind: "network", title: "Connection problem",
            description: "Could not reach the server. Check your connection and try again."};
    }
    if (status === 401) {
        return {...base, kind: "unauthenticated", title: "Session expired", description: "Sign in again to continue."};
    }
    if (status === 403) {
        return {...base, kind: "guest", title: "Full account required",
            description: "Chat is available to registered users. Upgrade your guest account to continue."};
    }
    if (status === 404) {
        return {...base, kind: "notFound", title: "Not found", description: "This chat or message no longer exists."};
    }
    if (status === 409) {
        return {...base, kind: "busy", title: "Reply in progress",
            description: "Wait for the current reply to finish, then try again."};
    }
    if (status === 429) {
        const retryAfterSeconds = parseRetryAfter(input.retryAfter);
        return {...base, kind: "rateLimited", title: "Slow down", retryAfterSeconds,
            description: retryAfterSeconds
                ? `You have sent too many messages. Try again in ${formatRetryAfter(retryAfterSeconds)}.`
                : "You have sent too many messages. Try again later."};
    }
    if (status === 400) {
        return {...base, kind: "validation", title: "Invalid request",
            description: bodyField(body, "message") ?? "Check your message and try again."};
    }
    return {...base, kind: "server", title: "Something went wrong",
        description: "The chat service had a problem. Please try again in a moment."};
}

/** Maps an in-stream `error` SSE event. */
export function mapStreamError(code: string, message: string): ChatErrorInfo {
    return {kind: "server", title: "Reply interrupted", code,
        description: message.trim() || "The model stopped responding. You can retry."};
}
