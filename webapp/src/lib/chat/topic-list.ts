import {addDays, browserZone, startOfDayInZone, todayInZone} from "@/lib/time/zone";
import type {ChatTopic} from "@/lib/types/chat";
import {parseServerDate} from "@/lib/chat/dates";

export type TopicGroup = {label: string; topics: ChatTopic[]};
export type TopicLists = {pinned: ChatTopic[]; items: ChatTopic[]};

/** Buckets by calendar day in `zone` (defaults to the browser's), not by UTC day. */
export function groupTopicsByDate(topics: ChatTopic[], now: Date = new Date(), zone: string = browserZone()): TopicGroup[] {
    const todayYmd = todayInZone(zone, now);
    const today = startOfDayInZone(todayYmd, zone);
    const yesterday = startOfDayInZone(addDays(todayYmd, -1), zone);
    const weekAgo = startOfDayInZone(addDays(todayYmd, -7), zone);
    const groups: TopicGroup[] = [
        {label: "Today", topics: []},
        {label: "Yesterday", topics: []},
        {label: "Previous 7 days", topics: []},
        {label: "Older", topics: []},
    ];
    for (const t of topics) {
        const d = parseServerDate(t.updatedAt);
        const index = d >= today ? 0 : d >= yesterday ? 1 : d >= weekAgo ? 2 : 3;
        groups[index].topics.push(t);
    }
    return groups.filter(g => g.topics.length > 0);
}

const mapBoth = (l: TopicLists, fn: (t: ChatTopic) => ChatTopic): TopicLists =>
    ({pinned: l.pinned.map(fn), items: l.items.map(fn)});

export const applyRename = (l: TopicLists, id: string, title: string): TopicLists =>
    mapBoth(l, t => (t.id === id ? {...t, title} : t));

export const applyDelete = (l: TopicLists, id: string): TopicLists =>
    ({pinned: l.pinned.filter(t => t.id !== id), items: l.items.filter(t => t.id !== id)});

export function applyPinned(l: TopicLists, id: string, isPinned: boolean): TopicLists {
    const found = [...l.pinned, ...l.items].find(t => t.id === id);
    if (!found) return l;
    const updated = {...found, isPinned};
    const rest = applyDelete(l, id);
    if (isPinned) return {pinned: [updated, ...rest.pinned], items: rest.items};
    const items = [...rest.items, updated].sort(
        (a, b) => parseServerDate(b.updatedAt).getTime() - parseServerDate(a.updatedAt).getTime());
    return {pinned: rest.pinned, items};
}

/**
 * Merges a freshly fetched first page into the locally accumulated lists so a router.refresh()
 * does not collapse already-loaded older pages. Page 1 is authoritative; local items strictly
 * older than the oldest item on page 1 (i.e. loaded via "load more") are kept.
 */
export function mergeFirstPage(
    current: TopicLists & {nextCursor: string | null},
    fresh: TopicLists & {nextCursor: string | null},
): TopicLists & {nextCursor: string | null} {
    const last = fresh.items[fresh.items.length - 1];
    // Page 1 not full / no cursor -> nothing older exists beyond it.
    if (!last || fresh.nextCursor === null) return {...fresh};
    const lastTime = parseServerDate(last.updatedAt).getTime();
    const known = new Set([...fresh.pinned, ...fresh.items].map(t => t.id));
    const tail = current.items.filter(t => !known.has(t.id) && parseServerDate(t.updatedAt).getTime() < lastTime);
    if (tail.length === 0) return {...fresh};
    return {pinned: fresh.pinned, items: [...fresh.items, ...tail], nextCursor: current.nextCursor};
}

/** Returns the trimmed new title, or null when the rename is empty or unchanged (no request needed). */
export function normalizeRename(input: string, current: string): string | null {
    const next = input.trim();
    return !next || next === current ? null : next;
}
