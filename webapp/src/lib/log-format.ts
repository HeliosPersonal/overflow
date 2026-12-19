import pino from 'pino';

/**
 * Production log contract shared by the default and the OTEL-upgraded pino loggers.
 *
 * Follows the Olympus observability standard: one JSON object per line with
 * `timestamp` (RFC 3339 UTC), lower-case `level`, `message` and `service.name`.
 * `trace_id` / `span_id` are added by the logger mixin when a span is active.
 *
 * Edge Runtime safe: no Node-only imports.
 */
export const DEFAULT_SERVICE_NAME = 'overflow-webapp';

export function serviceName(): string {
    return process.env.OTEL_SERVICE_NAME || DEFAULT_SERVICE_NAME;
}

export function productionLogOptions(): pino.LoggerOptions {
    return {
        messageKey: 'message',
        base: { 'service.name': serviceName() },
        formatters: { level: (label: string) => ({ level: label }) },
        timestamp: () => `,"timestamp":"${new Date().toISOString()}"`,
    };
}
