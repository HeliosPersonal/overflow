import type {Account, User} from "next-auth";
import type {JWT} from "next-auth/jwt";
import {authConfig} from "@/lib/config";
import {createLogger} from "@/lib/logger";
import {decodeRealmRoles, fetchMyProfile} from "./token-utils";

const logger = createLogger('auth');

/** How often (seconds) the ProfileService data in the session is refreshed while the token is valid. */
const PROFILE_REFRESH_INTERVAL = 60;

/** Copies the mutable ProfileService fields onto the session user. */
function applyProfile(token: JWT, profile: { displayName?: string; reputation?: number; avatarUrl?: string | null }) {
    if (!token.user) return;
    token.user.displayName = profile.displayName ?? token.user.displayName;
    token.user.reputation = profile.reputation ?? token.user.reputation;
    token.user.avatarUrl = profile.avatarUrl !== undefined ? profile.avatarUrl : token.user.avatarUrl;
}

/** Initial sign in with the Credentials provider. */
function onCredentialsSignIn(token: JWT, user: User, now: number): JWT {
    token.user = {
        id: user.id,
        displayName: user.displayName,
        reputation: user.reputation,
        roles: (user as typeof user & { roles: string[] }).roles ?? [],
        email: user.email || '',
        emailVerified: user.emailVerified ?? null,
        isAnonymous: user.isAnonymous,
        avatarUrl: user.avatarUrl ?? null,
    };

    token.accessToken = (user as typeof user & { accessToken: string }).accessToken;
    token.refreshToken = (user as typeof user & { refreshToken: string }).refreshToken;
    token.accessTokenExpires = (user as typeof user & {
        accessTokenExpires: number
    }).accessTokenExpires;
    token.profileLastFetched = now;
    token.error = undefined;
    return token;
}

/** Initial sign in with the Keycloak (SSO) provider. */
async function onKeycloakSignIn(
    token: JWT,
    account: Account & { access_token: string; refresh_token: string },
    now: number,
): Promise<JWT> {
    let profileData = null;
    try {
        profileData = await fetchMyProfile(account.access_token);
    } catch (profileError) {
        logger.warn({err: profileError}, 'Profile fetch failed, using defaults');
    }

    const kcRoles = decodeRealmRoles(account.access_token);

    token.user = profileData
        ? {...profileData, id: profileData.userId ?? profileData.id, roles: kcRoles}
        : {
            id: '',
            displayName: '',
            reputation: 0,
            roles: kcRoles,
            email: '',
            emailVerified: null,
            avatarUrl: null
        };
    token.accessToken = account.access_token
    token.refreshToken = account.refresh_token;
    token.accessTokenExpires = now + account.expires_in!;
    token.profileLastFetched = now;
    token.error = undefined;
    return token;
}

/**
 * Token still valid — but periodically re-fetch the profile from ProfileService so session data
 * (displayName/reputation) stays reasonably current. Mutable profile data displayed in the UI
 * (UserMenu) is fetched directly from ProfileService in TopNav — this is just for session consistency.
 */
async function refreshProfileIfStale(token: JWT, now: number): Promise<JWT> {
    const lastFetched = token.profileLastFetched ?? 0;

    if ((now - lastFetched >= PROFILE_REFRESH_INTERVAL) && token.accessToken) {
        try {
            const profile = await fetchMyProfile(token.accessToken);
            if (profile) applyProfile(token, profile);
        } catch {
            // Non-fatal — keep existing session values
        }
        token.profileLastFetched = now;
    }

    return token;
}

/** Token expired — exchange the refresh token and re-sync the profile. */
async function refreshAccessToken(token: JWT, now: number): Promise<JWT> {
    try {
        const response = await fetch(`${authConfig.kcInternal}/protocol/openid-connect/token`, {
            method: 'POST',
            headers: {'Content-Type': 'application/x-www-form-urlencoded'},
            body: new URLSearchParams({
                grant_type: 'refresh_token',
                client_id: authConfig.kcClientId,
                client_secret: authConfig.kcSecret,
                refresh_token: token.refreshToken as string
            })
        })

        const refreshed = await response.json()

        if (!response.ok) {
            logger.error({body: refreshed}, 'Failed to refresh token');
            token.error = 'RefreshAccessTokenError';
            return token;
        }

        token.accessToken = refreshed.access_token;
        token.refreshToken = refreshed.refresh_token;
        token.accessTokenExpires = now + refreshed.expires_in!;

        // Re-fetch profile from ProfileService on every token refresh
        // so displayName/reputation stay current (ProfileService = source of truth)
        try {
            const profile = await fetchMyProfile(refreshed.access_token);
            if (profile) applyProfile(token, profile);
        } catch (profileError) {
            // Non-fatal — keep existing session values
            logger.warn({err: profileError}, 'Profile re-fetch on refresh failed');
        }
        token.profileLastFetched = now;
    } catch (error) {
        logger.error({err: error}, 'Token refresh error');
        token.error = 'RefreshAccessTokenError';
    }

    return token;
}

export async function jwtCallback({token, account, user}: {
    token: JWT;
    account?: Account | null;
    user?: User;
}): Promise<JWT> {
    try {
        const now = Math.floor(Date.now() / 1000);

        if (account?.provider === 'credentials' && user) {
            return onCredentialsSignIn(token, user, now);
        }

        if (account?.provider === 'keycloak' && account.access_token && account.refresh_token) {
            return await onKeycloakSignIn(
                token, account as Account & { access_token: string; refresh_token: string }, now,
            );
        }

        if (token.accessTokenExpires && now < token.accessTokenExpires) {
            return await refreshProfileIfStale(token, now);
        }

        return await refreshAccessToken(token, now);
    } catch (error) {
        logger.error({err: error}, 'JWT callback error');
        return token;
    }
}
