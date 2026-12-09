import type {ChatMessage} from "@/lib/types/chat";
import {parseServerDate} from "@/lib/chat/dates";

export type Turn = {user: ChatMessage; variants: ChatMessage[]};

/** Groups the flat history into turns: one user message + all assistant variants answering it. */
export function buildTurns(messages: ChatMessage[]): Turn[] {
    const sorted = messages
        .filter(m => m.role !== "system")
        .sort((a, b) => parseServerDate(a.createdAt).getTime() - parseServerDate(b.createdAt).getTime());

    const turns: Turn[] = [];
    const byUserId = new Map<string, Turn>();
    for (const m of sorted) {
        if (m.role === "user") {
            const turn: Turn = {user: m, variants: []};
            turns.push(turn);
            byUserId.set(m.id, turn);
        } else {
            const turn = (m.parentMessageId ? byUserId.get(m.parentMessageId) : undefined) ?? turns.at(-1);
            turn?.variants.push(m);
        }
    }
    return turns;
}

/** Index of the variant to show: the selected one (clamped) or the latest. `-1` when there are none. */
export function clampVariantIndex(selected: number | undefined, count: number): number {
    if (count === 0) return -1;
    if (selected === undefined) return count - 1;
    return Math.min(Math.max(selected, 0), count - 1);
}
