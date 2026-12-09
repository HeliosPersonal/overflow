import {describe, expect, it} from "vitest";
import {buildClientHeaders, jsonError} from "./proxy-helpers";

describe("buildClientHeaders", () => {
    it("passes only content-type and retry-after, and disables buffering/caching", () => {
        const upstream = new Headers({
            "Content-Type": "text/event-stream", "Retry-After": "30", "Set-Cookie": "a=b", "Server": "kestrel",
        });
        const h = buildClientHeaders(upstream);
        expect(h.get("content-type")).toBe("text/event-stream");
        expect(h.get("retry-after")).toBe("30");
        expect(h.get("set-cookie")).toBeNull();
        expect(h.get("server")).toBeNull();
        expect(h.get("cache-control")).toBe("no-cache, no-transform");
        expect(h.get("x-accel-buffering")).toBe("no");
    });
});

describe("jsonError", () => {
    it("returns the {code,message} envelope the client error mapper expects", async () => {
        const r = jsonError(401, "unauthenticated", "Sign in.");
        expect(r.status).toBe(401);
        expect(await r.json()).toEqual({code: "unauthenticated", message: "Sign in."});
    });
});
