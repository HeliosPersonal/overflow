import type {ReactNode} from "react";
import ChatLayoutClient from "@/components/chat/ChatLayoutClient";
import {listTopics} from "@/lib/actions/chat-actions";
import type {ChatTopicList} from "@/lib/types/chat";

const EMPTY: ChatTopicList = {pinned: [], items: [], nextCursor: null};

export default async function ChatLayout({children}: {children: ReactNode}) {
    const {data} = await listTopics();
    return <ChatLayoutClient initial={data ?? EMPTY}>{children}</ChatLayoutClient>;
}
