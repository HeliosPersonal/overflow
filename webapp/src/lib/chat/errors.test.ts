import {describe, expect, it} from "vitest";
import {formatRetryAfter, mapChatError, mapStreamError, parseRetryAfter} from "./errors";

describe("parseRetryAfter / formatRetryAfter", () => {
    it("parses integer seconds and ignores junk", () => {
        expect(parseRetryAfter("12")).toBe(12);
        expect(parseRetryAfter("0")).toBe(1);
        expect(parseRetryAfter("soon")).toBeUndefined();
        expect(parseRetryAfter(null)).toBeUndefined();
    });
    it("formats seconds, minutes and hours", () => {
        expect(formatRetryAfter(1)).toBe("1 second");
        expect(formatRetryAfter(45)).toBe("45 seconds");
        expect(formatRetryAfter(61)).toBe("2 minutes");
        expect(formatRetryAfter(7200)).toBe("2 hours");
    });
});

describe("mapChatError", () => {
    it("maps 403 to a guest/upgrade error", () => {
        const e = mapChatError({status: 403});
        expect(e.kind).toBe("guest");
    });
    it("maps 409 to busy", () => {
        const e = mapChatError({status: 409, body: {code: "generation_in_progress", message: "x"}});
        expect(e.kind).toBe("busy");
        expect(e.code).toBe("generation_in_progress");
    });
    it("maps 429 with Retry-After", () => {
        const e = mapChatError({status: 429, body: {code: "rate_limited"}, retryAfter: "30"});
        expect(e.kind).toBe("rateLimited");
        expect(e.retryAfterSeconds).toBe(30);
        expect(e.description).toContain("30 seconds");
    });
    it("maps 429 without Retry-After", () => {
        expect(mapChatError({status: 429}).description).toBe("You have sent too many messages. Try again later.");
    });
    it("maps 404, 401, 400 (using the server message) and 5xx", () => {
        expect(mapChatError({status: 404}).kind).toBe("notFound");
        expect(mapChatError({status: 401}).kind).toBe("unauthenticated");
        const v = mapChatError({status: 400, body: {code: "content_too_long", message: "Message is too long."}});
        expect(v).toMatchObject({kind: "validation", description: "Message is too long.", code: "content_too_long"});
        expect(mapChatError({status: 502}).kind).toBe("server");
    });
    it("maps a missing status to a network error", () => {
        expect(mapChatError({}).kind).toBe("network");
    });
});

describe("mapStreamError", () => {
    it("wraps mid-stream error events", () => {
        expect(mapStreamError("provider_error", "boom")).toMatchObject({kind: "server", description: "boom", code: "provider_error"});
        expect(mapStreamError("x", "").description).toBe("The model stopped responding. You can retry.");
    });
});
