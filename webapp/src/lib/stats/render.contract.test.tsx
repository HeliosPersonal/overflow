import {describe, expect, it} from "vitest";
import {renderToStaticMarkup} from "react-dom/server";
import ProfileChatStats from "@/app/(main)/profiles/[id]/ProfileChatStats";
import ModelsTable from "@/app/(main)/admin/stats/ModelsTable";
import {adminModelsSchema, myChatStatsSchema} from "@/lib/schemas/chat-stats";
import me from "@/lib/schemas/__fixtures__/stats-me.json";
import meEmpty from "@/lib/schemas/__fixtures__/stats-me-empty.json";
import models from "@/lib/schemas/__fixtures__/stats-admin-models.json";

const text = (html: string) => html.replace(/<[^>]+>/g, "|").replace(/\|+/g, "|");

describe("components rendered from real backend JSON", () => {
    it("profile tiles show the backend totals", () => {
        const t = text(renderToStaticMarkup(<ProfileChatStats stats={myChatStatsSchema.parse(me)} today="2026-12-10"/>));
        expect(t).toContain("|Chats|2|");
        expect(t).toContain("|Messages|4|");
        expect(t).toContain("|Tokens|504|"); // 177 + 327
        expect(t).toContain("|Favourite model|qwen3.5:4b|");
        expect(t).toContain("2 active days");
    });

    it("profile with no data shows the empty state, not zeros", () => {
        const t = text(renderToStaticMarkup(<ProfileChatStats stats={myChatStatsSchema.parse(meEmpty)} today="2026-12-10"/>));
        expect(t).toContain("No chats yet");
        expect(t).not.toContain("Favourite model");
    });

    it("admin models table shows replies, shares, latency, tokens and thumbs", () => {
        const t = text(renderToStaticMarkup(<ModelsTable models={adminModelsSchema.parse(models)}/>));
        expect(t).toContain("|qwen3.5:4b|5|14%|29%|1 s / 4 s|250 ms / 2 s|199 / 349|75%|(3↑ 1↓)");
        expect(t).toContain("|qwen3:8b|3|25%|0%|500 ms / 15 s|250 ms / 4 s|53 / 75|0%|(0↑ 1↓)");
    });
});
