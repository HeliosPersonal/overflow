import {describe, expect, it} from "vitest";
import {z} from "zod";
import {parseStatsResponse} from "./parse";

const schema = z.object({n: z.number()});

describe("parseStatsResponse", () => {
    it("passes errors through untouched", () => {
        const res = parseStatsResponse({data: null, error: {message: "nope", status: 403}}, schema);
        expect(res).toEqual({data: null, error: {message: "nope", status: 403}});
    });

    it("returns validated data", () => {
        expect(parseStatsResponse({data: {n: 1}}, schema)).toEqual({data: {n: 1}});
    });

    it("turns an unexpected shape into a 502 error", () => {
        const res = parseStatsResponse({data: {n: "x"}}, schema);
        expect(res.data).toBeNull();
        expect(res.error?.status).toBe(502);
    });

    it("treats empty data without error as an invalid response", () => {
        const res = parseStatsResponse({data: null}, schema);
        expect(res.error?.status).toBe(502);
    });
});
