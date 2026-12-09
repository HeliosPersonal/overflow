import {apiConfig} from "@/lib/config";

/** Realm roles from the (unverified) payload of a Keycloak access token; `[]` if it can't be decoded. */
export function decodeRealmRoles(accessToken: string): string[] {
    try {
        const payload = JSON.parse(Buffer.from(accessToken.split('.')[1], 'base64').toString());
        return payload?.realm_access?.roles ?? [];
    } catch {
        return [];
    }
}

/**
 * Fetches `/profiles/me` from ProfileService (source of truth for displayName/reputation/avatar).
 * Returns `null` when the backend is unavailable or answers with a non-2xx status; network errors
 * propagate so callers can log them in their own context.
 */
export async function fetchMyProfile(accessToken: string) {
    const res = await fetch(`${apiConfig.baseUrl}/profiles/me`, {
        headers: {Authorization: `Bearer ${accessToken}`},
    });
    return res.ok ? await res.json() : null;
}
