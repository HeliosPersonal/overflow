import {create} from "zustand";
import {initialStreamState, streamReducer, type StreamAction, type StreamState} from "@/lib/chat/streamReducer";

export type PendingStart = {topicId: string; content: string; modelId: string; webSearch: boolean};

type ChatStore = StreamState & {
    /** Composer toggle for the next message; only effective when the selected model supports tools. */
    webSearch: boolean;
    setWebSearch: (value: boolean) => void;
    /** Set by `/chat` right before navigating to the freshly created topic; consumed by that topic's ChatWindow. */
    pendingStart: PendingStart | null;
    dispatch: (action: StreamAction) => void;
    queueStart: (pending: PendingStart) => void;
    takePendingStart: (topicId: string) => PendingStart | null;
};

export const useChatStore = create<ChatStore>((set, get) => ({
    ...initialStreamState,
    webSearch: false,
    setWebSearch: (value) => set({webSearch: value}),
    pendingStart: null,
    dispatch: (action) => set((state) => streamReducer(state, action)),
    queueStart: (pending) => set({pendingStart: pending}),
    takePendingStart: (topicId) => {
        const pending = get().pendingStart;
        if (pending && pending.topicId === topicId) {
            set({pendingStart: null});
            return pending;
        }
        return null;
    },
}));
