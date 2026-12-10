import {describe, expect, it} from "vitest";
import {
    guidSchema, MAX_MESSAGE_CHARS, parseChatStreamEvent, regenerateSchema, renameTopicSchema, sendMessageSchema,
} from "./chat";

const ID = "0199aaaa-bbbb-7ccc-8ddd-eeeeffff0001";

describe("sendMessageSchema", () => {
    it("trims and accepts valid input", () => {
        const r = sendMessageSchema.parse({content: "  hi  ", modelId: "m"});
        expect(r.content).toBe("hi");
    });
    it("rejects empty and too-long content", () => {
        expect(sendMessageSchema.safeParse({content: "   ", modelId: "m"}).success).toBe(false);
        expect(sendMessageSchema.safeParse({content: "x".repeat(MAX_MESSAGE_CHARS + 1), modelId: "m"}).success).toBe(false);
    });
    it("requires a model", () => {
        expect(sendMessageSchema.safeParse({content: "hi", modelId: ""}).success).toBe(false);
    });
});

describe("regenerateSchema / renameTopicSchema / guidSchema", () => {
    it("allows missing or null modelId on regenerate", () => {
        expect(regenerateSchema.safeParse({}).success).toBe(true);
        expect(regenerateSchema.safeParse({modelId: null}).success).toBe(true);
        expect(regenerateSchema.safeParse({modelId: ""}).success).toBe(false);
    });
    it("limits titles to 1..120 chars after trimming", () => {
        expect(renameTopicSchema.parse({title: "  Hello "}).title).toBe("Hello");
        expect(renameTopicSchema.safeParse({title: "  "}).success).toBe(false);
        expect(renameTopicSchema.safeParse({title: "x".repeat(121)}).success).toBe(false);
    });
    it("accepts v7 guids and rejects junk", () => {
        expect(guidSchema.safeParse(ID).success).toBe(true);
        expect(guidSchema.safeParse("../etc/passwd").success).toBe(false);
    });
});

describe("parseChatStreamEvent", () => {
    it("parses start", () => {
        const e = parseChatStreamEvent("start", JSON.stringify({userMessageId: ID, assistantMessageId: ID, modelId: "m"}));
        expect(e).toEqual({type: "start", userMessageId: ID, assistantMessageId: ID, modelId: "m"});
    });
    it("parses delta", () => {
        expect(parseChatStreamEvent("delta", '{"text":"Hel"}')).toEqual({type: "delta", text: "Hel"});
    });
    it("parses done and normalises a missing ttft to null", () => {
        const e = parseChatStreamEvent("done", '{"usage":{"promptTokens":3,"completionTokens":5,"estimated":false},"latencyMs":120}');
        expect(e).toEqual({type: "done", usage: {promptTokens: 3, completionTokens: 5, estimated: false}, latencyMs: 120, ttftMs: null});
    });
    it("parses error", () => {
        expect(parseChatStreamEvent("error", '{"code":"provider_error","message":"boom"}'))
            .toEqual({type: "error", code: "provider_error", message: "boom"});
    });
    it("returns null for unknown events, bad JSON and bad shapes", () => {
        expect(parseChatStreamEvent("ping", "{}")).toBeNull();
        expect(parseChatStreamEvent("delta", "not json")).toBeNull();
        expect(parseChatStreamEvent("delta", '{"text":5}')).toBeNull();
    });
});

describe("web search events", () => {
    it("parses tool_start", () => {
        expect(parseChatStreamEvent("tool_start", JSON.stringify({id: "c1", name: "web_search", query: "dotnet"})))
            .toEqual({type: "toolStart", id: "c1", name: "web_search", query: "dotnet"});
    });

    it("parses tool_end with sources", () => {
        const data = {id: "c1", failed: false, sources: [{title: "T", url: "https://a.example/x", snippet: "s"}]};
        expect(parseChatStreamEvent("tool_end", JSON.stringify(data)))
            .toEqual({type: "toolEnd", id: "c1", failed: false, sources: data.sources});
    });

    it("rejects tool_end with a non-http source url", () => {
        const data = {id: "c1", failed: false, sources: [{title: "T", url: "javascript:alert(1)", snippet: "s"}]};
        expect(parseChatStreamEvent("tool_end", JSON.stringify(data))).toBeNull();
    });

    it("returns null for malformed tool events", () => {
        expect(parseChatStreamEvent("tool_start", JSON.stringify({id: 1}))).toBeNull();
        expect(parseChatStreamEvent("tool_end", "not json")).toBeNull();
    });
});

describe("webSearch request flag", () => {
    it("is optional on send and regenerate", () => {
        expect(sendMessageSchema.safeParse({content: "hi", modelId: "m"}).success).toBe(true);
        expect(sendMessageSchema.safeParse({content: "hi", modelId: "m", webSearch: true}).data?.webSearch).toBe(true);
        expect(regenerateSchema.safeParse({modelId: "m", webSearch: true}).data?.webSearch).toBe(true);
        expect(sendMessageSchema.safeParse({content: "hi", modelId: "m", webSearch: "yes"}).success).toBe(false);
    });
});
