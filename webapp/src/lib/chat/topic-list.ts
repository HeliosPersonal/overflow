import {startOfDay, subDays} from "date-fns";
import type {ChatTopic} from "@/lib/types/chat";
import {parseServerDate} from "@/lib/chat/dates";

export type TopicGroup = {label: string; topics: ChatTopic[]};
export type TopicLists = {pinned: ChatTopic[]; items: ChatTopic[]};

export function groupTopicsByDate(topics: ChatTopic[], now: Date = new Date()): TopicGroup[] {
    const today = startOfDay(now);
    const yesterday = subDays(today, 1);
    const weekAgo = subDays(today, 7);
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
