import {notFound} from "next/navigation";
import {auth} from "@/auth";
import {FetchResponse} from "@/lib/types";
import type {Session} from "next-auth";
import { createLogger } from "@/lib/logger";
import { propagation, context } from "@opentelemetry/api";

const logger = createLogger('fetch-client');

export async function fetchClient<T>(
    url: string,
    method: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE',
    options: Omit<RequestInit, 'body'> & {body?: unknown; allow404?: boolean} = {}
): Promise<FetchResponse<T>> {
    const {body, allow404, ...rest} = options;
    const apiUrl = process.env.API_URL;
    if (!apiUrl) throw new Error('Missing API URL');

    // auth() can throw JWTSessionError when the browser has a stale session cookie
    // encrypted with a different AUTH_SECRET (e.g. left over from staging).
    // Treat this as unauthenticated — the invalid cookie will be cleared on next sign-in.
    let session: Session | null = null;
    try {
        session = await auth() as Session | null;
    } catch (e) {
        logger.warn({ err: e }, 'Failed to read session (stale cookie?)');
    }
    
    // Propagate the active OTEL trace context as W3C traceparent so .NET
    // backend services can join the same distributed trace in Grafana.
    const traceCarrier: Record<string, string> = {};
    propagation.inject(context.active(), traceCarrier);

    const headers: HeadersInit = {
        'Content-Type': 'application/json',
        ...traceCarrier,
        ...(session?.accessToken ? {Authorization: `Bearer ${session.accessToken}`} : {}),
        ...(rest.headers || {})
    }

    const startMs = Date.now();
    let response: Response;
    try {
        response = await fetch(apiUrl + url, {
            method,
            headers,
            ...(body ? {body: JSON.stringify(body)} : {}),
            ...rest
        });
    } catch (e) {
        const message = e instanceof Error ? e.message : 'Network error';
        logger.warn({ method, url, durationMs: Date.now() - startMs, error: message }, 'Fetch failed');
        return {data: null, error: {message: 'Backend unavailable. Please try again later.', status: 503}};
    }

    const durationMs = Date.now() - startMs;
    const contentType = response.headers.get('Content-type');
    const isJson = contentType?.includes('application/json')
        || contentType?.includes('application/problem+json');
    const parsed = isJson ? await response.json() : await response.text();
    
    if (!response.ok) {
        if (response.status === 404 && !allow404) return notFound();
        
        let message = '';
        
        if (response.status === 401) {
            const authHeader = response.headers.get('WWW-Authenticate');
            if (authHeader?.includes('error_description')) {
                const match = authHeader?.match(/error_description="(.+?)"/);
                if (match) message = match[1];
            } else {
                message = "You must be logged in to do that"
            }
        }
        
        if (!message) {
            if (typeof parsed === 'string') {
                message = parsed
            } else if (parsed?.message) {
                message = parsed?.message;
            } else {
                message = getFallbackMessage(response.status)
            }
        }

        if (response.status === 401) {
            // Expected on an expired/missing session (e.g. TopNav calling /profiles/me): the caller gets the error
            // and the proxy/auth gate handles re-authentication, so this is not a warning-level event.
            logger.info({ method, url, status: 401, durationMs, hadToken: !!session?.accessToken }, 'Backend request unauthorized');
        } else {
            logger.warn({ method, url, status: response.status, durationMs }, 'Backend request failed');
        }
        return {data: null, error: {message, status: response.status}}
    }

    logger.info({ method, url, status: response.status, durationMs }, 'Backend request');
    return {data: parsed as T};
}

function getFallbackMessage(status: number) {
    switch (status) {
        case 400: return 'Bad Request. Please check your input';
        case 403: return 'You do not have permission to access this resource';
        case 500: return 'Server error. Please try again later';
        default: return 'An unexpected error occurred. Please try again later';
    }
}
