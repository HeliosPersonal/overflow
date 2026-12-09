import type {Account, Session, User} from "next-auth";
import type {JWT} from "next-auth/jwt";
import {createLogger} from "@/lib/logger";

const logger = createLogger('auth');

export async function signInCallback({user, account}: { user: User; account?: Account | null }) {
    // Block credentials login for non-anonymous users who haven't verified their email.
    // Anonymous (guest) users are always allowed through — their emailVerified is null
    // but they must not be blocked (they have no real email to verify).
    // Keycloak SSO (provider='keycloak') handles verification on its own.
    if (account?.provider === 'credentials') {
        const u = user as typeof user & { emailVerified?: Date | null; isAnonymous?: boolean };
        if (!u.isAnonymous && !u.emailVerified) {
            logger.warn({email: user.email}, 'Login blocked — email not verified');
            return '/login?error=EMAIL_NOT_VERIFIED';
        }
    }
    return true;
}

export async function sessionCallback({session, token}: { session: Session; token: JWT }) {
    if (token.user) {
        session.user = {
            ...token.user,
            roles: token.user.roles ?? [],
        };
    }

    if (token.accessToken) {
        session.accessToken = token.accessToken;
    }

    if (token.accessTokenExpires) {
        session.expires = new Date(token.accessTokenExpires * 1000) as unknown as typeof session.expires;
    }

    // Propagate refresh error so middleware can detect it and sign the user out.
    // Without this the client has no idea the session is broken and all backend
    // calls silently return 401 until the NextAuth cookie eventually expires.
    if (token.error) {
        session.error = token.error as 'RefreshAccessTokenError';
    }

    return session;
}
