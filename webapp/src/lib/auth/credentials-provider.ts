import Credentials from "next-auth/providers/credentials";
import {authConfig} from "@/lib/config";
import {loginSchema} from "@/lib/validators/auth";
import {isAnonymousEmail} from "@/lib/keycloak-admin";
import {createLogger} from "@/lib/logger";
import {decodeRealmRoles, fetchMyProfile} from "./token-utils";

const logger = createLogger('auth');

/** Email + password sign-in via the Keycloak Direct Access Grant. */
export const credentialsProvider = Credentials({
    name: 'credentials',
    credentials: {
        email: {label: "Email", type: "email"},
        password: {label: "Password", type: "password"}
    },
    async authorize(credentials) {
        try {
            const validatedFields = loginSchema.safeParse(credentials);

            if (!validatedFields.success) {
                logger.error({err: validatedFields.error}, 'Credential validation failed');
                return null;
            }

            const {email, password} = validatedFields.data;

            // Authenticate with Keycloak using Direct Access Grant
            const tokenUrl = `${authConfig.kcInternal}/protocol/openid-connect/token`;

            const tokenResponse = await fetch(tokenUrl, {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/x-www-form-urlencoded',
                },
                body: new URLSearchParams({
                    grant_type: 'password',
                    client_id: authConfig.kcClientId,
                    client_secret: authConfig.kcSecret,
                    username: email,
                    password: password,
                    scope: 'openid profile email offline_access',
                }),
            });

            if (!tokenResponse.ok) {
                const errorData = await tokenResponse.text();
                logger.error({status: tokenResponse.status, body: errorData}, 'Keycloak authentication failed');
                return null;
            }

            const tokens = await tokenResponse.json();

            // Get user info
            const userInfoUrl = `${authConfig.kcInternal}/protocol/openid-connect/userinfo`;

            const userInfoResponse = await fetch(userInfoUrl, {
                headers: {
                    Authorization: `Bearer ${tokens.access_token}`,
                },
            });

            if (!userInfoResponse.ok) {
                logger.error({status: userInfoResponse.status}, 'Failed to fetch user info');
                return null;
            }

            const userInfo = await userInfoResponse.json();

            // Fetch user profile — optional, fall back to defaults if backend unavailable
            let profile = null;
            try {
                profile = await fetchMyProfile(tokens.access_token);
            } catch (profileError) {
                logger.warn({err: profileError}, 'Profile fetch failed, proceeding with defaults');
            }

            const isAnonymous = isAnonymousEmail(userInfo.email);

            // Resolve display name:
            //   1. ProfileService (source of truth for registered users)
            //   2. For anonymous users: Keycloak given_name (= the guest name they entered)
            //   3. Keycloak preferred_username (email for regular users)
            //   4. Keycloak full name (firstName + lastName)
            const displayName = profile?.displayName
                || (isAnonymous ? (userInfo.given_name || userInfo.name) : null)
                || userInfo.preferred_username
                || userInfo.name;

            return {
                id: userInfo.sub,
                email: userInfo.email,
                name: userInfo.name,
                displayName,
                reputation: profile?.reputation || 0,
                isAnonymous,
                // Anonymous users have emailVerified=true in Keycloak only to satisfy
                // Direct Access Grant — their placeholder email is not actually verified.
                // Use null (not false) — next-auth's User type uses Date|null.
                emailVerified: isAnonymous ? null : (userInfo.email_verified ? new Date() : null),
                avatarUrl: profile?.avatarUrl ?? null,
                roles: decodeRealmRoles(tokens.access_token),
                accessToken: tokens.access_token,
                refreshToken: tokens.refresh_token,
                accessTokenExpires: Math.floor(Date.now() / 1000) + tokens.expires_in,
            };
        } catch (error) {
            logger.error({err: error}, 'Authorize error');
            return null;
        }
    }
});
