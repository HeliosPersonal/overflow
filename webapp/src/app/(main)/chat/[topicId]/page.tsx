import {notFound} from "next/navigation";
import ChatWindow from "@/components/chat/ChatWindow";
import {getMessages, getTopic, listModels} from "@/lib/actions/chat-actions";
import {auth} from "@/auth";
import {guidSchema} from "@/lib/schemas/chat";

export default async function ChatTopicPage({params}: {params: Promise<{topicId: string}>}) {
    const {topicId} = await params;
    if (!guidSchema.safeParse(topicId).success) notFound();

    // fetchClient calls notFound() on a 404 (foreign or deleted topic — spec §3.3 returns 404, not 403).
    const [topic, messages, models, session] = await Promise.all([getTopic(topicId), getMessages(topicId), listModels(), auth()]);
    if (!topic.data || !messages.data) notFound();

    return <ChatWindow key={topicId} topic={topic.data} messages={messages.data} models={models.data ?? []} userId={session?.user?.id}/>;
}
