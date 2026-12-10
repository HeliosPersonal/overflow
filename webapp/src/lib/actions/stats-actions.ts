'use server';

import {fetchClient} from "@/lib/fetchClient";
import {
    adminModelsSchema,
    adminOverviewSchema,
    myChatStatsSchema,
    publicChatStatsSchema,
    type AdminOverview,
    type ModelSummary,
    type MyChatStats,
    type PublicChatStats,
} from "@/lib/schemas/chat-stats";
import {parseStatsResponse} from "@/lib/stats/parse";
import type {FetchResponse} from "@/lib/types";
import {getEffectiveZone} from "@/lib/time/server";

/** Server-action args are client-controlled: only a bounded integer may reach the query string. */
const safeDays = (days: number, fallback: number) =>
    Number.isInteger(days) && days >= 1 && days <= 3650 ? days : fallback;

/** Days are calendar days in the viewer's time zone (preference cookie, else browser, else UTC), validated and encoded here. */
const zoneParam = async () => `&tz=${encodeURIComponent(await getEffectiveZone())}`;

export async function getMyChatStats(days = 365): Promise<FetchResponse<MyChatStats>> {
    return parseStatsResponse(await fetchClient<unknown>(`/stats/me?days=${safeDays(days, 365)}${await zoneParam()}`, 'GET'), myChatStatsSchema);
}

/** Anonymous aggregate; the backend caches it for 5 minutes, so Next may too. */
export async function getPublicChatStats(days = 7): Promise<FetchResponse<PublicChatStats>> {
    return parseStatsResponse(
        await fetchClient<unknown>(`/stats/chat/public?days=${safeDays(days, 7)}${await zoneParam()}`, 'GET', {next: {revalidate: 300}}),
        publicChatStatsSchema,
    );
}

export async function getAdminOverview(days = 30): Promise<FetchResponse<AdminOverview>> {
    return parseStatsResponse(await fetchClient<unknown>(`/stats/admin/overview?days=${safeDays(days, 30)}${await zoneParam()}`, 'GET'), adminOverviewSchema);
}

export async function getAdminModels(days = 30): Promise<FetchResponse<ModelSummary[]>> {
    return parseStatsResponse(await fetchClient<unknown>(`/stats/admin/models?days=${safeDays(days, 30)}${await zoneParam()}`, 'GET'), adminModelsSchema);
}
