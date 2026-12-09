import NextAuth from "next-auth"
import Keycloak from "next-auth/providers/keycloak"
import {authConfig} from "@/lib/config";
import {createLogger} from "@/lib/logger";
import {credentialsProvider} from "@/lib/auth/credentials-provider";
import {jwtCallback} from "@/lib/auth/jwt-callback";
import {sessionCallback, signInCallback} from "@/lib/auth/session-callbacks";

const logger = createLogger('auth');

export const {handlers, signIn, signOut, auth} = NextAuth({
    debug: false,
    trustHost: true,
    logger: {
        error(error) {
            if (error.name === 'JWTSessionError') {
                logger.debug('Stale session cookie detected (JWTSessionError) — treating as unauthenticated');
                return;
            }
            logger.error({err: error}, 'Auth error');
        },
        warn(code) {
            logger.warn({code}, 'Auth warning');
        },
        debug(code, metadata) {
            logger.debug({code, metadata}, 'Auth debug');
        },
    },
    pages: {
        signIn: '/login',
        error: '/login',
    },
    providers: [
        credentialsProvider,
        Keycloak({
            clientId: authConfig.kcClientId,
            clientSecret: authConfig.kcSecret,
            authorization: {
                params: {scope: 'openid profile email offline_access'},
                url: `${authConfig.kcIssuer}/protocol/openid-connect/auth`
            },
            token: `${authConfig.kcInternal}/protocol/openid-connect/token`,
            userinfo: `${authConfig.kcInternal}/protocol/openid-connect/userinfo`,
        })
    ],
    callbacks: {
        signIn: signInCallback,
        jwt: jwtCallback,
        session: sessionCallback,
    }
});
