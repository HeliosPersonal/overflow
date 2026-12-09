'use client';

import type {ReactNode} from "react";
import ChatShell from "@/components/chat/ChatShell";
import TopicSidebar from "@/components/chat/TopicSidebar";
import type {ChatTopicList} from "@/lib/types/chat";

export default function ChatLayoutClient({initial, loadFailed = false, children}: {initial: ChatTopicList; loadFailed?: boolean; children: ReactNode}) {
    return (
        <ChatShell renderSidebar={(onNavigate) => <TopicSidebar initial={initial} loadFailed={loadFailed} onNavigate={onNavigate}/>}>
            {children}
        </ChatShell>
    );
}
