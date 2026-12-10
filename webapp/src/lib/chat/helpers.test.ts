import {describe, expect, it} from "vitest";
import {parseServerDate} from "./dates";
import {buildTurns, clampVariantIndex} from "./turns";
import {applyDelete, applyPinned, applyRename, groupTopicsByDate} from "./topic-list";
import {resolveModelId} from "./model-select";
import {isNearBottom} from "./scroll";
import type {ChatMessage, ChatModel, ChatTopic} from "@/lib/types/chat";

const msg = (over: Partial<ChatMessage>): ChatMessage => ({
    id: "m", role: "user", content: "", modelId: null, status: "completed", rating: null,
    parentMessageId: null, promptTokens: null, completionTokens: null, createdAt: "2026-12-09T10:00:00Z",
    sources: null, searchQueries: null, ...over,
});
const topic = (id: string, updatedAt: string, over: Partial<ChatTopic> = {}): ChatTopic =>
    ({id, title: id, isPinned: false, defaultModelId: "m", updatedAt, ...over});

describe("parseServerDate", () => {
    it("treats zone-less timestamps as UTC", () => {
        expect(parseServerDate("2026-12-09T10:00:00.123456").toISOString()).toBe("2026-12-09T10:00:00.123Z");
        expect(parseServerDate("2026-12-09T10:00:00Z").toISOString()).toBe("2026-12-09T10:00:00.000Z");
        expect(parseServerDate("2026-12-09T12:00:00+02:00").toISOString()).toBe("2026-12-09T10:00:00.000Z");
    });
});

describe("buildTurns", () => {
    it("groups assistant variants under their user message, in time order", () => {
        const turns = buildTurns([
            msg({id: "a2", role: "assistant", parentMessageId: "u1", createdAt: "2026-12-09T10:00:05Z"}),
            msg({id: "u1", createdAt: "2026-12-09T10:00:00Z"}),
            msg({id: "a1", role: "assistant", parentMessageId: "u1", createdAt: "2026-12-09T10:00:02Z"}),
            msg({id: "u2", createdAt: "2026-12-09T10:01:00Z"}),
            msg({id: "s", role: "system", createdAt: "2026-12-09T09:00:00Z"}),
        ]);
        expect(turns.map(t => t.user.id)).toEqual(["u1", "u2"]);
        expect(turns[0].variants.map(v => v.id)).toEqual(["a1", "a2"]);
        expect(turns[1].variants).toEqual([]);
    });
    it("clampVariantIndex defaults to the latest variant", () => {
        expect(clampVariantIndex(undefined, 3)).toBe(2);
        expect(clampVariantIndex(9, 3)).toBe(2);
        expect(clampVariantIndex(-1, 3)).toBe(0);
        expect(clampVariantIndex(0, 0)).toBe(-1);
    });
});

describe("groupTopicsByDate", () => {
    const now = new Date(2026, 11, 9, 15, 0, 0); // local time
    const at = (d: number, h = 12) => new Date(2026, 11, d, h).toISOString();
    it("buckets into Today / Yesterday / Previous 7 days / Older and drops empty groups", () => {
        const groups = groupTopicsByDate(
            [topic("t", at(9)), topic("y", at(8)), topic("w", at(4)), topic("o", at(1))], now);
        expect(groups.map(g => [g.label, g.topics.map(t => t.id)])).toEqual([
            ["Today", ["t"]], ["Yesterday", ["y"]], ["Previous 7 days", ["w"]], ["Older", ["o"]],
        ]);
        expect(groupTopicsByDate([topic("t", at(9))], now)).toHaveLength(1);
    });
});

describe("groupTopicsByDate in a time zone", () => {
    // 00:24 on 10 Dec in Kyiv is still 22:24 on 9 Dec UTC.
    const now = new Date("2026-12-09T22:24:00Z");
    it("treats a chat from 23:30 Kyiv time on the 9th as Yesterday in Kyiv but Today in UTC", () => {
        const t = [topic("late", "2026-12-09T21:30:00Z")];
        expect(groupTopicsByDate(t, now, "Europe/Kyiv").map(g => g.label)).toEqual(["Yesterday"]);
        expect(groupTopicsByDate(t, now, "UTC").map(g => g.label)).toEqual(["Today"]);
    });
});

describe("local topic list updates", () => {
    const lists = {
        pinned: [topic("p", "2026-12-09T09:00:00Z", {isPinned: true})],
        items: [topic("a", "2026-12-09T08:00:00Z"), topic("b", "2026-12-09T07:00:00Z")],
    };
    it("renames in either list", () => {
        expect(applyRename(lists, "p", "New").pinned[0].title).toBe("New");
        expect(applyRename(lists, "b", "New").items[1].title).toBe("New");
    });
    it("deletes from either list", () => {
        expect(applyDelete(lists, "a").items.map(t => t.id)).toEqual(["b"]);
        expect(applyDelete(lists, "p").pinned).toEqual([]);
    });
    it("pins (prepend to pinned) and unpins (re-insert by updatedAt)", () => {
        const pinned = applyPinned(lists, "b", true);
        expect(pinned.pinned.map(t => t.id)).toEqual(["b", "p"]);
        expect(pinned.pinned[0].isPinned).toBe(true);
        expect(pinned.items.map(t => t.id)).toEqual(["a"]);
        const unpinned = applyPinned(lists, "p", false);
        expect(unpinned.pinned).toEqual([]);
        expect(unpinned.items.map(t => t.id)).toEqual(["p", "a", "b"]);
    });
});

describe("resolveModelId", () => {
    const models: ChatModel[] = [
        {id: "a", displayName: "A", provider: "ollama", contextWindow: 1, isDefault: false, supportsTools: false},
        {id: "b", displayName: "B", provider: "ollama", contextWindow: 1, isDefault: true, supportsTools: false},
    ];
    it("prefers topic default, then stored, then server default, then first", () => {
        expect(resolveModelId({models, topicDefaultId: "a", stored: "b"})).toBe("a");
        expect(resolveModelId({models, topicDefaultId: "zzz", stored: "a"})).toBe("a");
        expect(resolveModelId({models, stored: "zzz"})).toBe("b");
        expect(resolveModelId({models: [models[0]]})).toBe("a");
        expect(resolveModelId({models: []})).toBeNull();
    });
});

describe("isNearBottom", () => {
    it("is true within the threshold", () => {
        expect(isNearBottom({scrollHeight: 1000, scrollTop: 520, clientHeight: 400})).toBe(true);
        expect(isNearBottom({scrollHeight: 1000, scrollTop: 100, clientHeight: 400})).toBe(false);
    });
});
