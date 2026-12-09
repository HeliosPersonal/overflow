'use server';

import {revalidatePath} from "next/cache";
import {fetchClient} from "@/lib/fetchClient";
import {createLogger} from "@/lib/logger";
import type {FetchResponse} from "@/lib/types";
import type {AdminModel, ModelPull, OllamaModel} from "@/lib/types/admin-models";
import {MODEL_ID_PATTERN, modelFormSchema, type ModelFormInput} from "@/lib/schemas/admin-models";

const logger = createLogger('admin-models-actions');

const invalid = (message: string): FetchResponse<never> => ({data: null, error: {message, status: 400}});

/** The catalog feeds the chat model selector too, so both views are refreshed after a change. */
function refresh() {
    revalidatePath('/admin/models');
    revalidatePath('/chat', 'layout');
}

export async function listAdminModels() {
    return fetchClient<AdminModel[]>('/chats/admin/models', 'GET');
}

export async function listOllamaModels() {
    return fetchClient<OllamaModel[]>('/chats/admin/ollama/models', 'GET');
}

export async function listPulls() {
    return fetchClient<ModelPull[]>('/chats/admin/ollama/pulls', 'GET');
}

export async function createAdminModel(input: ModelFormInput) {
    const parsed = modelFormSchema.safeParse(input);
    if (!parsed.success) return invalid(parsed.error.issues[0]?.message ?? 'Invalid model');
    const result = await fetchClient<AdminModel>('/chats/admin/models', 'POST', {body: parsed.data});
    if (result.error) logger.warn({id: parsed.data.id, error: result.error}, 'Model create failed');
    else {
        logger.info({id: parsed.data.id}, 'Model created');
        refresh();
    }
    return result;
}

export async function updateAdminModel(input: ModelFormInput, revision: number) {
    const parsed = modelFormSchema.safeParse(input);
    if (!parsed.success) return invalid(parsed.error.issues[0]?.message ?? 'Invalid model');
    const result = await fetchClient<AdminModel>('/chats/admin/models', 'PUT', {body: {...parsed.data, revision}, allow404: true});
    if (result.error) logger.warn({id: parsed.data.id, error: result.error}, 'Model update failed');
    else {
        logger.info({id: parsed.data.id}, 'Model updated');
        refresh();
    }
    return result;
}

export async function setDefaultAdminModel(id: string) {
    if (!MODEL_ID_PATTERN.test(id)) return invalid('Invalid model id');
    const result = await fetchClient<AdminModel>('/chats/admin/models/default', 'PUT', {body: {id}, allow404: true});
    if (result.error) logger.warn({id, error: result.error}, 'Set default model failed');
    else {
        logger.info({id}, 'Default model changed');
        refresh();
    }
    return result;
}

export async function deleteAdminModel(id: string) {
    if (!MODEL_ID_PATTERN.test(id)) return invalid('Invalid model id');
    const result = await fetchClient<void>(`/chats/admin/models?id=${encodeURIComponent(id)}`, 'DELETE', {allow404: true});
    if (result.error) logger.warn({id, error: result.error}, 'Model delete failed');
    else {
        logger.info({id}, 'Model deleted from the catalog');
        refresh();
    }
    return result;
}

export async function startPull(name: string) {
    if (!MODEL_ID_PATTERN.test(name)) return invalid('Invalid model name');
    const result = await fetchClient<ModelPull>('/chats/admin/ollama/pull', 'POST', {body: {name}});
    if (result.error) logger.warn({name, error: result.error}, 'Pull start failed');
    else logger.info({name}, 'Pull started');
    return result;
}

export async function deleteOllamaModel(name: string) {
    if (!MODEL_ID_PATTERN.test(name)) return invalid('Invalid model name');
    const result = await fetchClient<void>(`/chats/admin/ollama/models?name=${encodeURIComponent(name)}`, 'DELETE', {allow404: true});
    if (result.error) logger.warn({name, error: result.error}, 'Ollama delete failed');
    else {
        logger.info({name}, 'Model weights deleted from Ollama');
        revalidatePath('/admin/models');
    }
    return result;
}
