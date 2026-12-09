import type {ChatModel} from "@/lib/types/chat";

const STORAGE_KEY = "overflow.chat.model";

/** topic default → last used (localStorage) → server default → first model → null. */
export function resolveModelId(input: {models: ChatModel[]; topicDefaultId?: string | null; stored?: string | null}): string | null {
    const {models, topicDefaultId, stored} = input;
    const has = (id?: string | null) => !!id && models.some(m => m.id === id);
    if (has(topicDefaultId)) return topicDefaultId!;
    if (has(stored)) return stored!;
    return models.find(m => m.isDefault)?.id ?? models[0]?.id ?? null;
}

export function readStoredModel(): string | null {
    if (typeof window === "undefined") return null;
    try {
        return window.localStorage.getItem(STORAGE_KEY);
    } catch {
        return null;
    }
}

export function writeStoredModel(id: string): void {
    if (typeof window === "undefined") return;
    try {
        window.localStorage.setItem(STORAGE_KEY, id);
    } catch {
        /* storage unavailable (private mode) — selection just isn't remembered */
    }
}
