const FORWARDED = ["content-type", "retry-after"];

/** Headers for the browser response: a whitelist of upstream headers + SSE anti-buffering headers. */
export function buildClientHeaders(upstream: Headers): Headers {
    const headers = new Headers();
    for (const name of FORWARDED) {
        const value = upstream.get(name);
        if (value) headers.set(name, value);
    }
    headers.set("Cache-Control", "no-cache, no-transform");
    headers.set("X-Accel-Buffering", "no");
    return headers;
}

export function jsonError(status: number, code: string, message: string): Response {
    return Response.json({code, message}, {status, headers: {"Cache-Control": "no-store"}});
}
