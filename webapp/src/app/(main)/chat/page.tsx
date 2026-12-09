import NewChat from "@/components/chat/NewChat";
import {listModels} from "@/lib/actions/chat-actions";
import {auth} from "@/auth";

// Chat data is per-user: never prerender at build time (it would call the backend during `next build`).
export const dynamic = "force-dynamic";
export const metadata = {title: "Chat · Overflow"};

export default async function ChatPage() {
    const [{data: models}, session] = await Promise.all([listModels(), auth()]);
    return <NewChat models={models ?? []} userId={session?.user?.id}/>;
}
