'use server';

import {fetchClient} from "@/lib/fetchClient";
import {Profile, ThemePreference} from "@/lib/types";
import {revalidatePath} from "next/cache";
import {cookies} from "next/headers";
import {isValidZone, PREFERRED_ZONE_COOKIE} from "@/lib/time/zone";
import {EditProfileSchema} from "@/lib/schemas/editProfileSchema";
import {auth} from "@/auth";
import { createLogger } from "@/lib/logger";

const logger = createLogger('profile-actions');

export async function getProfileById(id: string) {
    return fetchClient<Profile>(`/profiles/${id}`, 'GET');
}

export async function editProfile(id: string, profile: EditProfileSchema) {
    const result = await fetchClient<Profile>(`/profiles/edit`, 'PUT', {body: profile});

    // ProfileService is the source of truth for display names + avatars.
    // Revalidate broadly so all pages (including TopNav which fetches /profiles/me) pick up changes.
    revalidatePath(`/profiles/${id}`);
    revalidatePath('/profiles');
    revalidatePath('/planning-poker');
    revalidatePath('/', 'layout');

    // Evict the cached profile in EstimationService so WebSocket broadcasts and
    // room listings fetch fresh avatar/display name from ProfileService.
    // This is lightweight — just a cache eviction, no DB writes.
    try {
        const apiUrl = process.env.API_URL;
        const session = await auth();
        if (apiUrl && session?.accessToken) {
            const evictRes = await fetch(`${apiUrl}/estimation/profile-cache`, {
                method: 'DELETE',
                headers: {
                    'Authorization': `Bearer ${session.accessToken}`,
                },
                cache: 'no-store',
            });
            if (!evictRes.ok) {
                const body = await evictRes.text().catch(() => '');
                logger.warn({ status: evictRes.status, body }, 'profile-cache eviction returned non-OK');
            }
        } else {
            logger.warn({ hasApiUrl: !!apiUrl, hasToken: !!session?.accessToken }, 'profile-cache eviction skipped — missing config');
        }
    } catch (e) {
        logger.warn({ err: e }, 'profile-cache eviction threw');
    }

    return result;
}

export async function updateThemePreference(themePreference: ThemePreference) {
    return fetchClient<void>('/profiles/theme', 'PUT', {body: {themePreference}});
}

export async function getMyThemePreference(): Promise<ThemePreference | null> {
    const {data} = await fetchClient<Profile>('/profiles/me', 'GET');
    return data?.themePreference ?? null;
}

/** The signed-in user's saved zone: a string, null for "automatic", or undefined when not signed in / unavailable. */
export async function getMyTimeZone(): Promise<string | null | undefined> {
    const {data} = await fetchClient<Profile>('/profiles/me', 'GET', {allow404: true});
    return data ? (data.timeZone ?? null) : undefined;
}

/** Saves the zone (null = automatic) and mirrors it into the preference cookie so server renders use it right away. */
export async function updateTimeZone(timeZone: string | null) {
    if (timeZone !== null && !isValidZone(timeZone)) {
        return {data: null, error: {message: 'Unknown time zone', status: 400}};
    }
    const result = await fetchClient<void>('/profiles/timezone', 'PUT', {body: {timeZone}});
    if (!result.error) {
        const jar = await cookies();
        if (timeZone) jar.set(PREFERRED_ZONE_COOKIE, timeZone, {path: '/', maxAge: 31_536_000, sameSite: 'lax'});
        else jar.delete(PREFERRED_ZONE_COOKIE);
        revalidatePath('/', 'layout');
    }
    return result;
}
