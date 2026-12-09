/**
 * Validates a `callbackUrl` taken from the query string so it can never send the user off-site
 * (open redirect). Only same-origin relative paths are accepted: a single leading '/', no
 * '//' or backslash at the start (browsers treat '/\' and '//' as protocol-relative), no scheme,
 * no control characters or whitespace, and no encoded slash/backslash lead that decodes to one.
 */
export function safeCallbackUrl(raw: string | null | undefined, fallback = "/"): string {
    if (!raw) return fallback;
    if (!raw.startsWith("/")) return fallback;
    if (raw.startsWith("//") || raw.startsWith("/\\")) return fallback;
    if (/[\u0000- \u007f-\u009f\\]/.test(raw)) return fallback;
    let decoded: string;
    try {
        decoded = decodeURIComponent(raw);
    } catch {
        return fallback;
    }
    if (decoded.startsWith("//") || decoded.startsWith("/\\") || /[\u0000-\u001f\u007f-\u009f]/.test(decoded)) return fallback;
    return raw;
}
