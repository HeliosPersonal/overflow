const compact = new Intl.NumberFormat("en", {notation: "compact", maximumFractionDigits: 1});

export function formatCompact(n: number): string {
    return compact.format(n);
}

export function formatMs(ms: number | null): string {
    if (ms === null) return "—";
    if (ms < 1000) return `${Math.round(ms)} ms`;
    const seconds = ms / 1000;
    return `${seconds >= 10 ? Math.round(seconds) : Number(seconds.toFixed(1))} s`;
}

export function formatPercent(share: number | null): string {
    return share === null ? "—" : `${Math.round(share * 100)}%`;
}
