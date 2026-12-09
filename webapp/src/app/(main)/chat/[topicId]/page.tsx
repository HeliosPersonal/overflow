import {notFound} from "next/navigation";
import type {Metadata} from "next";
import ChatWindow from "@/components/chat/ChatWindow";
import {getMessages, getTopic, listModels} from "@/lib/actions/chat-actions";
import {auth} from "@/auth";
import {guidSchema} from "@/lib/schemas/chat";

export async function generateMetadata({params}: {params: Promise<{topicId: string}>}): Promise<Metadata> {
    const {topicId} = await params;
    if (!guidSchema.safeParse(topicId).success) return {title: "Chat · Overflow"};
    const topic = await getTopic(topicId); // 404 → notFound() inside fetchClient
    return {title: topic.data?.title ? `${topic.data.title} · Overflow` : "Chat · Overflow"};
}

export default async function ChatTopicPage({params}: {params: Promise<{topicId: string}>}) {
    const {topicId} = await params;
    if (!guidSchema.safeParse(topicId).success) notFound();

    // fetchClient calls notFound() on a real 404 (foreign or deleted topic — spec §3.3 returns 404, not 403).
    // Any other failure (5xx / backend unavailable) must surface via the error boundary, not a fake "Not found".
    const [topic, messages, models, session] = await Promise.all([getTopic(topicId), getMessages(topicId), listModels(), auth()]);
    if (topic.error || messages.error) throw new Error(topic.error?.message ?? messages.error?.message ?? "Failed to load chat.");
    if (!topic.data || !messages.data) throw new Error("Failed to load chat.");

    return <ChatWindow key={topicId} topic={topic.data} messages={messages.data} models={models.data ?? []} userId={session?.user?.id}/>;
}
