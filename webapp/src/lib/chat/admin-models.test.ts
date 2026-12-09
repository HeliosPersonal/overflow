import {describe, expect, it} from "vitest";
import {formatBytes, hasRunningPull, installedNames, pullFor, pullPercent} from "./admin-models";
import type {ModelPull} from "@/lib/types/admin-models";

const pull = (over: Partial<ModelPull> = {}): ModelPull => ({
    name: "m:1", status: "running", completed: 0, total: 0, error: null,
    startedAt: "2026-12-09T10:00:00Z", updatedAt: "2026-12-09T10:00:01Z", ...over,
});

describe("formatBytes", () => {
    it.each([
        [0, "0 B"], [512, "512 B"], [1536, "1.5 KB"], [5_000_000_000, "4.7 GB"],
    ])("formats %d as %s", (n, expected) => expect(formatBytes(n)).toBe(expected));
});

describe("pullPercent", () => {
    it("is 0 until the total is known and caps at 100", () => {
        expect(pullPercent(pull())).toBe(0);
        expect(pullPercent(pull({completed: 50, total: 200}))).toBe(25);
        expect(pullPercent(pull({completed: 300, total: 200}))).toBe(100);
    });

    it("is 100 for a completed pull", () => {
        expect(pullPercent(pull({status: "completed", completed: 0, total: 0}))).toBe(100);
    });
});

describe("pull helpers", () => {
    it("hasRunningPull is true only for running pulls", () => {
        expect(hasRunningPull([pull({status: "completed"}), pull({status: "interrupted"})])).toBe(false);
        expect(hasRunningPull([pull({status: "completed"}), pull()])).toBe(true);
        expect(hasRunningPull([])).toBe(false);
    });

    it("pullFor finds the pull of a model", () => {
        const pulls = [pull({name: "a"}), pull({name: "b", status: "failed"})];
        expect(pullFor(pulls, "b")?.status).toBe("failed");
        expect(pullFor(pulls, "zzz")).toBeUndefined();
    });

    it("installedNames builds a lookup set", () => {
        const set = installedNames([{name: "a", size: 1, modifiedAt: "x"}]);
        expect(set.has("a")).toBe(true);
        expect(set.has("b")).toBe(false);
        expect(installedNames(null).size).toBe(0);
    });
});
