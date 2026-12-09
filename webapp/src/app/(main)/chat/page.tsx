import NewChat from "@/components/chat/NewChat";
import {listModels} from "@/lib/actions/chat-actions";
import {auth} from "@/auth";

export const metadata = {title: "Chat · Overflow"};

export default async function ChatPage() {
    const [{data: models}, session] = await Promise.all([listModels(), auth()]);
    return <NewChat models={models ?? []} userId={session?.user?.id}/>;
}
