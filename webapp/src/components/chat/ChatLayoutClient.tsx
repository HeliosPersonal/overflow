'use client';

import type {ReactNode} from "react";
import ChatShell from "@/components/chat/ChatShell";
import TopicSidebar from "@/components/chat/TopicSidebar";
import type {ChatTopicList} from "@/lib/types/chat";

export default function ChatLayoutClient({initial, children}: {initial: ChatTopicList; children: ReactNode}) {
    return (
        <ChatShell renderSidebar={(onNavigate) => <TopicSidebar initial={initial} onNavigate={onNavigate}/>}>
            {children}
        </ChatShell>
    );
}
