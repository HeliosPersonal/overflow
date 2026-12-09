import type {ModelPull, OllamaModel} from "@/lib/types/admin-models";

const UNITS = ["B", "KB", "MB", "GB", "TB"];

export function formatBytes(bytes: number): string {
    if (!Number.isFinite(bytes) || bytes <= 0) return "0 B";
    let value = bytes;
    let unit = 0;
    while (value >= 1024 && unit < UNITS.length - 1) {
        value /= 1024;
        unit++;
    }
    return unit === 0 ? `${Math.round(value)} B` : `${value.toFixed(1)} ${UNITS[unit]}`;
}

export function pullPercent(pull: ModelPull): number {
    if (pull.status === "completed") return 100;
    if (pull.total <= 0) return 0;
    return Math.min(100, Math.max(0, Math.round((pull.completed / pull.total) * 100)));
}

export const hasRunningPull = (pulls: ModelPull[]): boolean => pulls.some(p => p.status === "running");

export const pullFor = (pulls: ModelPull[], name: string): ModelPull | undefined => pulls.find(p => p.name === name);

export const installedNames = (installed: OllamaModel[] | null): Set<string> => new Set((installed ?? []).map(m => m.name));
