'use client';

import {useCallback, useEffect, useRef, useState} from "react";
import Link from "next/link";
import {usePathname, useRouter} from "next/navigation";
import {Pin, Plus, Search} from "lucide-react";
import {buttonVariants} from "@heroui/react";
import {TextInput} from "@/components/ui/Field";
import TopicItem, {type TopicChange} from "@/components/chat/TopicItem";
import {listTopics} from "@/lib/actions/chat-actions";
import {useDebouncedValue} from "@/lib/hooks/useDebouncedValue";
import {useTimeZone} from "@/components/TimeZoneProvider";
import {applyDelete, applyPinned, applyRename, groupTopicsByDate, mergeFirstPage, type TopicLists} from "@/lib/chat/topic-list";
import type {ChatTopic, ChatTopicList} from "@/lib/types/chat";

type SearchResults = {q: string; topics: ChatTopic[]; failed: boolean};

export default function TopicSidebar({initial, loadFailed = false, onNavigate}: {initial: ChatTopicList; loadFailed?: boolean; onNavigate?: () => void}) {
    const pathname = usePathname();
    const router = useRouter();
    const activeId = pathname.startsWith("/chat/") ? pathname.split("/")[2] : null;

    // Server data is authoritative for page 1: when a refresh delivers a new `initial`, merge it in
    // while keeping older pages the user already loaded (a plain reset collapsed the list).
    const [seenInitial, setSeenInitial] = useState(initial);
    const [lists, setLists] = useState<TopicLists>({pinned: initial.pinned, items: initial.items});
    const [nextCursor, setNextCursor] = useState<string | null>(initial.nextCursor);
    if (seenInitial !== initial) {
        setSeenInitial(initial);
        const merged = mergeFirstPage({...lists, nextCursor}, initial);
        setLists({pinned: merged.pinned, items: merged.items});
        setNextCursor(merged.nextCursor);
    }

    // Date groups depend on the local timezone: compute them only after mount so the server-rendered
    // markup (process timezone) never disagrees with the client (hydration mismatch).
    const zone = useTimeZone();
    const [now, setNow] = useState<Date | null>(null);
    useEffect(() => {
        // eslint-disable-next-line react-hooks/set-state-in-effect -- mount-only client clock (see above)
        setNow(new Date());
    }, []);

    const [query, setQuery] = useState("");
    const debounced = useDebouncedValue(query, 300).trim();
    const [results, setResults] = useState<SearchResults | null>(null);
    const [searchNonce, setSearchNonce] = useState(0);

    useEffect(() => {
        if (!debounced) return;
        let cancelled = false;
        void listTopics({q: debounced}).then(({data}) => {
            if (!cancelled) setResults({q: debounced, topics: data?.items ?? [], failed: !data});
        });
        return () => { cancelled = true; };
    }, [debounced, searchNonce]);

    const searching = debounced.length > 0;
    const searchTopics = searching && results?.q === debounced ? results.topics : null;

    const loadingRef = useRef(false);
    const [loadMoreFailed, setLoadMoreFailed] = useState(false);
    const loadMore = useCallback(async () => {
        if (loadingRef.current || !nextCursor) return;
        loadingRef.current = true;
        try {
            const {data} = await listTopics({cursor: nextCursor});
            if (!data) { setLoadMoreFailed(true); return; }
            setLoadMoreFailed(false);
            setLists(l => ({...l, items: [...l.items, ...data.items.filter(n => !l.items.some(i => i.id === n.id))]}));
            setNextCursor(data.nextCursor);
        } catch {
            setLoadMoreFailed(true);
        } finally {
            loadingRef.current = false;
        }
    }, [nextCursor]);

    const sentinel = useRef<HTMLDivElement>(null);
    useEffect(() => {
        const el = sentinel.current;
        if (!el || searching || loadMoreFailed) return;
        const io = new IntersectionObserver(entries => { if (entries[0]?.isIntersecting) void loadMore(); });
        io.observe(el);
        return () => io.disconnect();
    }, [loadMore, searching, loadMoreFailed]);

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
                    ) : results?.failed ? (
                        <p role="alert" className="px-3 py-2 text-sm text-danger">
                            Search failed.{" "}
                            <button type="button" className="underline" onClick={() => { setResults(null); setSearchNonce(n => n + 1); }}>Retry</button>
                        </p>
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
                        {now === null && lists.items.length > 0 && (
                            <ul className="mb-3 flex flex-col gap-0.5">{lists.items.map(renderItem)}</ul>
                        )}
                        {now !== null && groupTopicsByDate(lists.items, now, zone).map(group => (
                            <section key={group.label} className="mb-3">
                                <h3 className="mb-1 px-3 text-xs font-semibold uppercase tracking-wide text-foreground-500">{group.label}</h3>
                                <ul className="flex flex-col gap-0.5">{group.topics.map(renderItem)}</ul>
                            </section>
                        ))}
                        {lists.pinned.length === 0 && lists.items.length === 0 && (
                            loadFailed ? (
                                <p role="alert" className="px-3 py-2 text-sm text-danger">
                                    Couldn&apos;t load your chats.{" "}
                                    <button type="button" className="underline" onClick={() => router.refresh()}>Retry</button>
                                </p>
                            ) : (
                                <p className="px-3 py-2 text-sm text-foreground-500">No chats yet. Start one!</p>
                            )
                        )}
                        {loadMoreFailed && (
                            <p role="alert" className="px-3 py-2 text-sm text-danger">
                                Couldn&apos;t load more chats.{" "}
                                <button type="button" className="underline" onClick={() => void loadMore()}>Retry</button>
                            </p>
                        )}
                        <div ref={sentinel} className="h-px"/>
                    </>
                )}
            </nav>
        </div>
    );
}
