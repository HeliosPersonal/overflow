export type ModelVisibility = "all" | "adminsOnly";

/** One row of the shared model catalog (`GET /chats/admin/models`). */
export type AdminModel = {
    id: string;
    displayName: string;
    provider: string;
    contextWindow: number;
    supportsTools: boolean;
    enabled: boolean;
    visibility: ModelVisibility;
    isDefault: boolean;
    sortOrder: number;
    /** Optimistic-concurrency token: send it back on update. */
    revision: number;
    updatedBy: string | null;
    updatedAt: string;
};

export type OllamaModel = {
    name: string;
    size: number;
    modifiedAt: string;
};

export type PullStatus = "running" | "completed" | "failed" | "interrupted";

export type ModelPull = {
    name: string;
    status: PullStatus;
    completed: number;
    total: number;
    error: string | null;
    startedAt: string;
    updatedAt: string;
};
