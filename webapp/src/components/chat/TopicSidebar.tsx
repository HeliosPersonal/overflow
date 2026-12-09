'use client';

import {useCallback, useEffect, useRef, useState} from "react";
import Link from "next/link";
import {usePathname} from "next/navigation";
import {Pin, Plus, Search} from "lucide-react";
import {buttonVariants} from "@heroui/react";
import {TextInput} from "@/components/ui/Field";
import TopicItem, {type TopicChange} from "@/components/chat/TopicItem";
import {listTopics} from "@/lib/actions/chat-actions";
import {useDebouncedValue} from "@/lib/hooks/useDebouncedValue";
import {applyDelete, applyPinned, applyRename, groupTopicsByDate, type TopicLists} from "@/lib/chat/topic-list";
import type {ChatTopic, ChatTopicList} from "@/lib/types/chat";

type SearchResults = {q: string; topics: ChatTopic[]};

export default function TopicSidebar({initial, onNavigate}: {initial: ChatTopicList; onNavigate?: () => void}) {
    const pathname = usePathname();
    const activeId = pathname.startsWith("/chat/") ? pathname.split("/")[2] : null;

    // Server data is authoritative: when a refresh delivers a new `initial`, reset the local copy.
    const [seenInitial, setSeenInitial] = useState(initial);
    const [lists, setLists] = useState<TopicLists>({pinned: initial.pinned, items: initial.items});
    const [nextCursor, setNextCursor] = useState<string | null>(initial.nextCursor);
    if (seenInitial !== initial) {
        setSeenInitial(initial);
        setLists({pinned: initial.pinned, items: initial.items});
        setNextCursor(initial.nextCursor);
    }

    const [query, setQuery] = useState("");
    const debounced = useDebouncedValue(query, 300).trim();
    const [results, setResults] = useState<SearchResults | null>(null);

    useEffect(() => {
        if (!debounced) return;
        let cancelled = false;
        void listTopics({q: debounced}).then(({data}) => {
            if (!cancelled) setResults({q: debounced, topics: data?.items ?? []});
        });
        return () => { cancelled = true; };
    }, [debounced]);

    const searching = debounced.length > 0;
    const searchTopics = searching && results?.q === debounced ? results.topics : null;

    const loadingRef = useRef(false);
    const loadMore = useCallback(async () => {
        if (loadingRef.current || !nextCursor) return;
        loadingRef.current = true;
        const {data} = await listTopics({cursor: nextCursor});
        loadingRef.current = false;
        if (!data) return;
        setLists(l => ({...l, items: [...l.items, ...data.items.filter(n => !l.items.some(i => i.id === n.id))]}));
        setNextCursor(data.nextCursor);
    }, [nextCursor]);

    const sentinel = useRef<HTMLDivElement>(null);
    useEffect(() => {
        const el = sentinel.current;
        if (!el || searching) return;
        const io = new IntersectionObserver(entries => { if (entries[0]?.isIntersecting) void loadMore(); });
        io.observe(el);
        return () => io.disconnect();
    }, [loadMore, searching]);

    function onChanged(change: TopicChange) {
        setLists(l => change.kind === "rename" ? applyRename(l, change.id, change.title)
            : change.kind === "pin" ? applyPinned(l, change.id, change.isPinned)
            : applyDelete(l, change.id));
        setResults(r => {
            if (!r) return r;
            if (change.kind === "delete") return {...r, topics: r.topics.filter(t => t.id !== change.id)};
            if (change.kind === "rename") return {...r, topics: r.topics.map(t => t.id === change.id ? {...t, title: change.title} : t)};
            return {...r, topics: r.topics.map(t => t.id === change.id ? {...t, isPinned: change.isPinned} : t)};
        });
    }

    const renderItem = (t: ChatTopic) => (
        <TopicItem key={t.id} topic={t} active={t.id === activeId} onNavigate={onNavigate} onChanged={onChanged}/>
    );

    return (
        <div className="flex h-full min-h-0 flex-col gap-3">
            <Link href="/chat" onClick={onNavigate} className={buttonVariants({variant: "primary", className: "w-full"})}>
                <Plus className="h-4 w-4"/> New chat
            </Link>

            <TextInput
                aria-label="Search chats"
                placeholder="Search chats"
                value={query}
                onValueChange={setQuery}
                startContent={<Search className="h-4 w-4 text-foreground-500"/>}
                isClearable
                onClear={() => setQuery("")}
            />

            <nav aria-label="Chats" className="min-h-0 flex-1 overflow-y-auto pr-1">
                {searching ? (
                    searchTopics === null ? (
                        <p className="px-3 py-2 text-sm text-foreground-500">Searching…</p>
                    ) : searchTopics.length === 0 ? (
                        <p className="px-3 py-2 text-sm text-foreground-500">No chats found.</p>
                    ) : (
                        <ul className="flex flex-col gap-0.5">{searchTopics.map(renderItem)}</ul>
                    )
                ) : (
                    <>
                        {lists.pinned.length > 0 && (
                            <section className="mb-3">
                                <h3 className="mb-1 flex items-center gap-1.5 px-3 text-xs font-semibold uppercase tracking-wide text-foreground-500">
                                    <Pin className="h-3 w-3"/> Pinned
                                </h3>
                                <ul className="flex flex-col gap-0.5">{lists.pinned.map(renderItem)}</ul>
                            </section>
                        )}
                        {groupTopicsByDate(lists.items).map(group => (
                            <section key={group.label} className="mb-3">
                                <h3 className="mb-1 px-3 text-xs font-semibold uppercase tracking-wide text-foreground-500">{group.label}</h3>
                                <ul className="flex flex-col gap-0.5">{group.topics.map(renderItem)}</ul>
                            </section>
                        ))}
                        {lists.pinned.length === 0 && lists.items.length === 0 && (
                            <p className="px-3 py-2 text-sm text-foreground-500">No chats yet. Start one!</p>
                        )}
                        <div ref={sentinel} className="h-px"/>
                    </>
                )}
            </nav>
        </div>
    );
}
