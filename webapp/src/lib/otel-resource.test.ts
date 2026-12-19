import { describe, expect, it } from 'vitest';
import { buildResourceAttributes, parseResourceAttributes } from './otel-resource';

describe('parseResourceAttributes', () => {
    it('parses comma separated pairs and keeps "=" inside values', () => {
        expect(parseResourceAttributes('a=1, b=x=y,bad,=no')).toEqual({ a: '1', b: 'x=y' });
    });
    it('returns an empty object for undefined', () => {
        expect(parseResourceAttributes(undefined)).toEqual({});
    });
});

describe('buildResourceAttributes', () => {
    it('applies standard defaults', () => {
        const attrs = buildResourceAttributes({ APP_ENV: 'staging' });
        expect(attrs['service.name']).toBe('overflow-webapp');
        expect(attrs['service.namespace']).toBe('overflow');
        expect(attrs['deployment.environment.name']).toBe('staging');
    });
    it('lets the environment override defaults', () => {
        const attrs = buildResourceAttributes({
            OTEL_SERVICE_NAME: 'overflow-web',
            OTEL_RESOURCE_ATTRIBUTES: 'service.version=abc123,deployment.environment.name=production',
        });
        expect(attrs['service.name']).toBe('overflow-web');
        expect(attrs['service.version']).toBe('abc123');
        expect(attrs['deployment.environment.name']).toBe('production');
    });
});
