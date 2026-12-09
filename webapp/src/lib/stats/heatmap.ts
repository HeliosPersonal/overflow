export type HeatmapLevel = 0 | 1 | 2 | 3 | 4;
export type HeatmapCell = {date: string; messages: number; level: HeatmapLevel} | null;

const DAY_MS = 86_400_000;

function toIso(ms: number): string {
    return new Date(ms).toISOString().slice(0, 10);
}

/**
 * GitHub-style grid: `weeks` columns × 7 rows (Sunday first), the last column ends on `endDate`
 * (cells after it are `null`). Level 0 = no activity; 1–4 scale against the busiest day.
 */
export function buildHeatmap(
    daily: ReadonlyArray<{date: string; messages: number}>,
    endDate: string,
    weeks = 53,
): HeatmapCell[][] {
    const counts = new Map(daily.map(d => [d.date, d.messages]));
    const max = Math.max(0, ...counts.values());
    const endMs = Date.parse(`${endDate}T00:00:00Z`);
    const lastIndex = (weeks - 1) * 7 + new Date(endMs).getUTCDay();

    const columns: HeatmapCell[][] = [];
    for (let w = 0; w < weeks; w++) {
        const column: HeatmapCell[] = [];
        for (let d = 0; d < 7; d++) {
            const index = w * 7 + d;
            if (index > lastIndex) {
                column.push(null);
                continue;
            }
            const date = toIso(endMs - (lastIndex - index) * DAY_MS);
            const messages = counts.get(date) ?? 0;
            const level = (messages === 0 || max === 0 ? 0 : Math.min(4, Math.max(1, Math.ceil((messages / max) * 4)))) as HeatmapLevel;
            column.push({date, messages, level});
        }
        columns.push(column);
    }
    return columns;
}
