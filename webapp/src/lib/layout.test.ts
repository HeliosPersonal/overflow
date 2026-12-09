import {describe, expect, it} from "vitest";
import {showRightSidebar} from "@/lib/layout";

describe("showRightSidebar", () => {
    it("shows on profile pages", () => {
        expect(showRightSidebar("/profiles/abc-123")).toBe(true);
        expect(showRightSidebar("/profiles")).toBe(true);
    });

    it("hides on chat, poker, admin, home and legacy Q&A paths", () => {
        for (const p of ["/", "/chat", "/chat/42", "/planning-poker", "/planning-poker/new", "/admin/users", "/admin/stats", "/auth-gate", "/questions"]) {
            expect(showRightSidebar(p), p).toBe(false);
        }
    });

    it("does not match look-alike prefixes", () => {
        expect(showRightSidebar("/profilesx")).toBe(false);
    });
});
