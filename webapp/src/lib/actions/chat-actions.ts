'use server';

import {revalidatePath} from "next/cache";
import {fetchClient} from "@/lib/fetchClient";
import type {FetchResponse} from "@/lib/types";
import type {ChatMessage, ChatModel, ChatRating, ChatTopic, ChatTopicList} from "@/lib/types/chat";
import {guidSchema, renameTopicSchema} from "@/lib/schemas/chat";

const invalid = (message: string): FetchResponse<never> => ({data: null, error: {message, status: 400}});
const refreshChatLayout = () => revalidatePath('/chat', 'layout');

export async function listModels() {
    return fetchClient<ChatModel[]>('/chats/models', 'GET');
}

export async function listTopics(params: {q?: string; cursor?: string} = {}) {
    const qs = new URLSearchParams();
    if (params.q?.trim()) qs.set('q', params.q.trim());
    if (params.cursor) qs.set('cursor', params.cursor);
    const suffix = qs.size > 0 ? `?${qs.toString()}` : '';
    return fetchClient<ChatTopicList>(`/chats/topics${suffix}`, 'GET', {allow404: true});
}

/** 404 → Next.js not-found page (used by the topic route). */
export async function getTopic(topicId: string) {
    if (!guidSchema.safeParse(topicId).success) return invalid('Invalid topic id');
    return fetchClient<ChatTopic>(`/chats/topics/${topicId}`, 'GET');
}

/** 404 → Next.js not-found page (used by the topic route). */
export async function getMessages(topicId: string) {
    if (!guidSchema.safeParse(topicId).success) return invalid('Invalid topic id');
    return fetchClient<ChatMessage[]>(`/chats/topics/${topicId}/messages`, 'GET');
}

export async function createTopic(modelId?: string) {
    const result = await fetchClient<ChatTopic>('/chats/topics', 'POST', {body: {modelId: modelId ?? null}, allow404: true});
    if (!result.error) refreshChatLayout();
    return result;
}

export async function updateTopic(
    topicId: string,
    patch: {title?: string; isPinned?: boolean; defaultModelId?: string},
) {
    if (!guidSchema.safeParse(topicId).success) return invalid('Invalid topic id');
    const body: {title?: string; isPinned?: boolean; defaultModelId?: string} = {};
    if (patch.title !== undefined) {
        const parsed = renameTopicSchema.safeParse({title: patch.title});
        if (!parsed.success) return invalid(parsed.error.issues[0]?.message ?? 'Invalid title');
        body.title = parsed.data.title;
    }
    if (patch.isPinned !== undefined) body.isPinned = patch.isPinned;
    if (patch.defaultModelId !== undefined) body.defaultModelId = patch.defaultModelId;

    const result = await fetchClient<ChatTopic>(`/chats/topics/${topicId}`, 'PATCH', {body, allow404: true});
    if (!result.error) refreshChatLayout();
    return result;
}

export async function deleteTopic(topicId: string) {
    if (!guidSchema.safeParse(topicId).success) return invalid('Invalid topic id');
    const result = await fetchClient<void>(`/chats/topics/${topicId}`, 'DELETE', {allow404: true});
    if (!result.error) refreshChatLayout();
    return result;
}

/** Not followed by revalidation: the UI updates optimistically and the next refresh reconciles. */
export async function rateMessage(messageId: string, rating: ChatRating | null) {
    if (!guidSchema.safeParse(messageId).success) return invalid('Invalid message id');
    return fetchClient<void>(`/chats/messages/${messageId}/rating`, 'PUT', {body: {rating}, allow404: true});
}
