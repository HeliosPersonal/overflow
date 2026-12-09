import {describe, expect, it} from "vitest";
import {safeCallbackUrl} from "@/lib/safe-callback";

describe("safeCallbackUrl", () => {
    it.each([
        ["/", "/"],
        ["/chat", "/chat"],
        ["/chat/abc?x=1#h", "/chat/abc?x=1#h"],
        ["/planning-poker/123", "/planning-poker/123"],
    ])("accepts same-origin path %s", (raw, expected) => {
        expect(safeCallbackUrl(raw)).toBe(expected);
    });

    it.each([
        "javascript:alert(1)", "JaVaScRiPt:alert(1)", "data:text/html,x", "//evil.com", "///evil.com",
        "/\\evil.com", "\\\\evil.com", "\\evil.com", "https://evil.com", "http://evil.com/x", "evil.com", "chat",
        "/\tevil", "/\nevil.com", "/\u0000x", "/%2F%2Fevil.com/..", "/%5Cevil.com", "%2F%2Fevil.com",
        "/ /evil", " //evil.com", "/\u007fx",
    ])("rejects %j", (raw) => {
        expect(safeCallbackUrl(raw)).toBe("/");
    });

    it("rejects encoded slash/backslash lead and falls back", () => {
        expect(safeCallbackUrl("/%2f/evil.com")).toBe("/");
        expect(safeCallbackUrl("/%5cevil.com")).toBe("/");
    });

    it("handles empty / nullish and custom fallback", () => {
        expect(safeCallbackUrl(null)).toBe("/");
        expect(safeCallbackUrl(undefined)).toBe("/");
        expect(safeCallbackUrl("")).toBe("/");
        expect(safeCallbackUrl("https://evil.com", "/chat")).toBe("/chat");
    });
});
