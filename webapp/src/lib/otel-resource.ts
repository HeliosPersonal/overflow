/**
 * OpenTelemetry resource attributes following the Olympus observability standard.
 *
 * Defaults are used only when the environment does not provide a value:
 * `OTEL_SERVICE_NAME` and `OTEL_RESOURCE_ATTRIBUTES` (comma separated `key=value`) win.
 */
import { DEFAULT_SERVICE_NAME } from './log-format';

export function parseResourceAttributes(raw: string | undefined): Record<string, string> {
    const result: Record<string, string> = {};
    if (!raw) return result;
    for (const part of raw.split(',')) {
        const index = part.indexOf('=');
        if (index <= 0) continue;
        const key = part.slice(0, index).trim();
        const value = part.slice(index + 1).trim();
        if (key && value) result[key] = value;
    }
    return result;
}

export function buildResourceAttributes(env: Record<string, string | undefined> = process.env): Record<string, string> {
    const fromEnv = parseResourceAttributes(env.OTEL_RESOURCE_ATTRIBUTES);
    const attributes: Record<string, string> = {
        'service.name': DEFAULT_SERVICE_NAME,
        'service.namespace': 'overflow',
        'service.version': env.npm_package_version ?? '1.0.0',
        'deployment.environment.name': env.APP_ENV ?? 'development',
        ...fromEnv,
    };
    if (env.OTEL_SERVICE_NAME) attributes['service.name'] = env.OTEL_SERVICE_NAME;
    return attributes;
}
