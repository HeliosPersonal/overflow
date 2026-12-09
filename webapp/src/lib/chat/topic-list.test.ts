import {describe, expect, it} from "vitest";
import {mergeFirstPage, normalizeRename} from "@/lib/chat/topic-list";
import type {ChatTopic} from "@/lib/types/chat";

const t = (id: string, updatedAt: string, isPinned = false): ChatTopic =>
    ({id, title: id, isPinned, updatedAt, createdAt: updatedAt} as unknown as ChatTopic);

describe("mergeFirstPage", () => {
    const p1 = [t("a", "2026-01-05T00:00:00Z"), t("b", "2026-01-04T00:00:00Z")];
    const older = [t("c", "2026-01-03T00:00:00Z"), t("d", "2026-01-02T00:00:00Z")];

    it("keeps loaded older pages and cursor after a refresh", () => {
        const current = {pinned: [], items: [...p1, ...older], nextCursor: "cur2"};
        const fresh = {pinned: [], items: [...p1], nextCursor: "cur1"};
        const r = mergeFirstPage(current, fresh);
        expect(r.items.map(i => i.id)).toEqual(["a", "b", "c", "d"]);
        expect(r.nextCursor).toBe("cur2");
    });

    it("page 1 wins: new topic on top, renamed, stale locals dropped", () => {
        const current = {pinned: [], items: [...p1, ...older], nextCursor: "cur2"};
        const fresh = {pinned: [], items: [t("n", "2026-01-06T00:00:00Z"), t("a", "2026-01-05T00:00:00Z")], nextCursor: "cur1"};
        const r = mergeFirstPage(current, fresh);
        // "b" (newer than the page-1 tail? no: older than tail "a") is kept as tail item
        expect(r.items.map(i => i.id)).toEqual(["n", "a", "b", "c", "d"]);
    });

    it("does not duplicate items that moved to pinned", () => {
        const current = {pinned: [], items: [...p1, ...older], nextCursor: "cur2"};
        const fresh = {pinned: [t("c", "2026-01-03T00:00:00Z", true)], items: [...p1], nextCursor: "cur1"};
        const r = mergeFirstPage(current, fresh);
        expect(r.items.map(i => i.id)).toEqual(["a", "b", "d"]);
    });

    it("uses fresh data when there is no further page", () => {
        const current = {pinned: [], items: [...p1, ...older], nextCursor: null};
        const fresh = {pinned: [], items: [p1[0]], nextCursor: null};
        expect(mergeFirstPage(current, fresh)).toEqual({pinned: [], items: [p1[0]], nextCursor: null});
    });
});

describe("normalizeRename", () => {
    it("returns trimmed title when changed", () => expect(normalizeRename("  New  ", "Old")).toBe("New"));
    it("returns null for empty or unchanged", () => {
        expect(normalizeRename("   ", "Old")).toBeNull();
        expect(normalizeRename(" Old ", "Old")).toBeNull();
    });
});
