import {describe, expect, it} from "vitest";
import {MODEL_ID_PATTERN, modelFormSchema} from "./admin-models";

const valid = {id: "qwen3:8b", displayName: "Qwen 3 8B", contextWindow: 32768, supportsTools: true, enabled: true, visibility: "all" as const};

describe("modelFormSchema", () => {
    it("accepts a valid model", () => {
        expect(modelFormSchema.safeParse(valid).success).toBe(true);
    });

    it("trims id and display name", () => {
        const r = modelFormSchema.safeParse({...valid, id: "  qwen3:8b ", displayName: "  Qwen  "});
        expect(r.data).toMatchObject({id: "qwen3:8b", displayName: "Qwen"});
    });

    it.each(["", "-bad", "has space", "semi;colon", "a".repeat(101)])("rejects the id %j", (id) => {
        expect(modelFormSchema.safeParse({...valid, id}).success).toBe(false);
    });

    it("accepts registry-style ids with slashes", () => {
        expect(MODEL_ID_PATTERN.test("hf.co/org/model:Q4-K-M")).toBe(true);
    });

    it.each([0, 511, 2_000_001, 1.5, Number.NaN])("rejects the context window %s", (contextWindow) => {
        expect(modelFormSchema.safeParse({...valid, contextWindow}).success).toBe(false);
    });

    it("rejects an empty or too long display name and an unknown visibility", () => {
        expect(modelFormSchema.safeParse({...valid, displayName: "  "}).success).toBe(false);
        expect(modelFormSchema.safeParse({...valid, displayName: "x".repeat(101)}).success).toBe(false);
        expect(modelFormSchema.safeParse({...valid, visibility: "everyone"}).success).toBe(false);
    });
});
