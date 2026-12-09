import type {ReactNode} from "react";
import ChatLayoutClient from "@/components/chat/ChatLayoutClient";
import {listTopics} from "@/lib/actions/chat-actions";
import type {ChatTopicList} from "@/lib/types/chat";

export const dynamic = "force-dynamic";

const EMPTY: ChatTopicList = {pinned: [], items: [], nextCursor: null};

export default async function ChatLayout({children}: {children: ReactNode}) {
    const {data, error} = await listTopics();
    // A failed list must not read as "No chats yet": tell the sidebar so it can show a retry state.
    return <ChatLayoutClient initial={data ?? EMPTY} loadFailed={!data && !!error}>{children}</ChatLayoutClient>;
}
