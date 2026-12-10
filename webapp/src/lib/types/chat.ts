export type ChatMessageRole = "user" | "assistant" | "system";
export type ChatMessageStatus = "completed" | "stopped" | "failed";
export type ChatRating = "up" | "down";

export type ChatModel = {
    id: string;
    displayName: string;
    provider: string;
    contextWindow: number;
    isDefault: boolean;
    supportsTools: boolean;
};

export type ChatSource = {
    title: string;
    url: string;
    snippet: string;
};

export type ChatTopic = {
    id: string;
    title: string;
    isPinned: boolean;
    defaultModelId: string;
    updatedAt: string;
};

export type ChatTopicList = {
    pinned: ChatTopic[];
    items: ChatTopic[];
    nextCursor: string | null;
};

export type ChatMessage = {
    id: string;
    role: ChatMessageRole;
    content: string;
    modelId: string | null;
    status: ChatMessageStatus;
    rating: ChatRating | null;
    parentMessageId: string | null;
    promptTokens: number | null;
    completionTokens: number | null;
    createdAt: string;
    /** Web sources cited by this reply, in citation order; null when no search was performed. */
    sources: ChatSource[] | null;
    searchQueries: string[] | null;
};
