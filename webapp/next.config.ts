import type { NextConfig } from "next";

const nextConfig: NextConfig = {
    output: 'standalone',
    // Spec D9: the Q&A is gone; old links land on the chat. `/questions/:path*` also matches `/questions`.
    // statusCode (not `permanent: true`) because Next serves `permanent` as 308 and the spec says 301.
    async redirects() {
        return [
            {source: '/questions/:path*', destination: '/chat', statusCode: 301},
        ];
    },
    allowedDevOrigins: [
        "http://host.docker.internal:3000",
        "host.docker.internal",
    ],
    logging: {
        fetches: {
            fullUrl: true
        }
    },
    // Keep OTEL and Infisical packages in Node.js require() context, not bundled by webpack.
    // Bundling them causes TransformStream / fetch monkey-patch conflicts with Next.js 16 internals.
    serverExternalPackages: [
        '@opentelemetry/sdk-node',
        '@opentelemetry/auto-instrumentations-node',
        '@opentelemetry/exporter-trace-otlp-http',
        '@opentelemetry/exporter-metrics-otlp-http',
        '@opentelemetry/exporter-logs-otlp-http',
        '@opentelemetry/sdk-metrics',
        '@opentelemetry/sdk-logs',
        '@opentelemetry/resources',
        '@opentelemetry/semantic-conventions',
        '@infisical/sdk',
        'pino',
        'pino-pretty',
    ],
};

export default nextConfig;
