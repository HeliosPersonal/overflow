import {beforeEach, describe, expect, it, vi} from "vitest";
import type {ModelFormInput} from "@/lib/schemas/admin-models";

const fetchClient = vi.hoisted(() => vi.fn());

vi.mock("@/lib/fetchClient", () => ({fetchClient}));
vi.mock("@/lib/logger", () => ({
    createLogger: () => ({info: vi.fn(), warn: vi.fn(), error: vi.fn(), debug: vi.fn()}),
}));
vi.mock("next/cache", () => ({revalidatePath: vi.fn()}));

import {
    createAdminModel,
    deleteAdminModel,
    deleteOllamaModel,
    setDefaultAdminModel,
    startPull,
    updateAdminModel,
} from "./admin-models-actions";

const validInput: ModelFormInput = {
    id: "qwen3:8b",
    displayName: "Qwen 3 8B",
    contextWindow: 32768,
    supportsTools: true,
    enabled: true,
    visibility: "all",
};

function lastOptions(): Record<string, unknown> {
    const call = fetchClient.mock.calls.at(-1);
    expect(call).toBeDefined();
    return call![2] ?? {};
}

describe("admin model actions and fetchClient 404 handling", () => {
    beforeEach(() => {
        fetchClient.mockReset();
        fetchClient.mockResolvedValue({data: null, error: {message: "Model not found", status: 404}});
    });

    it("updateAdminModel passes allow404 so a business 404 comes back as an error", async () => {
        const result = await updateAdminModel(validInput, 3);
        expect(fetchClient).toHaveBeenCalledTimes(1);
        expect(lastOptions()).toMatchObject({allow404: true});
        expect(result.error?.status).toBe(404);
    });

    it("setDefaultAdminModel passes allow404", async () => {
        await setDefaultAdminModel("qwen3:8b");
        expect(lastOptions()).toMatchObject({allow404: true});
    });

    it("deleteAdminModel passes allow404 (DELETE with an options object)", async () => {
        await deleteAdminModel("qwen3:8b");
        expect(fetchClient.mock.calls.at(-1)?.[1]).toBe("DELETE");
        expect(lastOptions()).toMatchObject({allow404: true});
    });

    it("deleteOllamaModel passes allow404 (DELETE with an options object)", async () => {
        await deleteOllamaModel("qwen3:8b");
        expect(fetchClient.mock.calls.at(-1)?.[1]).toBe("DELETE");
        expect(lastOptions()).toMatchObject({allow404: true});
    });

    it("createAdminModel keeps the default 404 handling (no allow404)", async () => {
        await createAdminModel(validInput);
        expect(lastOptions().allow404).toBeFalsy();
    });

    it("startPull keeps the default 404 handling (no allow404)", async () => {
        await startPull("qwen3:8b");
        expect(lastOptions().allow404).toBeFalsy();
    });
});
