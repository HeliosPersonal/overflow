/** Recharts takes colour strings; CSS variables keep light/dark theme parity with zero hex literals. */
export const CHART = {
    grid: "var(--divider)",
    axis: "var(--foreground-500)",
    tooltipBg: "var(--content2)",
    tooltipText: "var(--foreground-800)",
    /** Categorical series order: brand, success, warning, danger, secondary. */
    series: ["var(--primary)", "var(--success)", "var(--warning)", "var(--danger)", "var(--secondary)"],
} as const;
