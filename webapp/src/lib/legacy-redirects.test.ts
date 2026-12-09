import {describe, expect, it} from "vitest";
import nextConfig from "../../next.config";

describe("legacy Q&A redirects (spec D9)", () => {
    it("301-redirects /questions and everything below it to /chat", async () => {
        const rules = await nextConfig.redirects?.();
        expect(rules).toEqual([
            {source: "/questions/:path*", destination: "/chat", statusCode: 301},
        ]);
    });

    it("uses statusCode 301, not permanent:true (which Next serves as 308)", async () => {
        const rules = (await nextConfig.redirects?.()) ?? [];
        for (const rule of rules) {
            expect("permanent" in rule).toBe(false);
            expect("statusCode" in rule && rule.statusCode).toBe(301);
        }
    });
});
