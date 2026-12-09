import {Surface} from "@/components/ui/Surface";
import {formatCompact, formatMs, formatPercent} from "@/lib/stats/format";
import type {ModelSummary} from "@/lib/schemas/chat-stats";

const HEAD = ["Model", "Replies", "Failed", "Stopped", "Latency p50 / p95", "TTFT p50 / p95", "Tokens in / out", "Thumbs up"];

export default function ModelsTable({models}: { models: ModelSummary[] }) {
    return (
        <Surface className="overflow-x-auto">
            <table className="w-full min-w-[720px] text-left text-sm">
                <thead>
                    <tr className="text-foreground-500">
                        {HEAD.map(h => <th key={h} className="px-4 py-3 font-medium">{h}</th>)}
                    </tr>
                </thead>
                <tbody>
                    {models.length === 0 ? (
                        <tr><td colSpan={HEAD.length} className="px-4 py-6 text-center text-foreground-500">No data yet</td></tr>
                    ) : models.map(m => (
                        <tr key={m.modelId} className="odd:bg-content3/40">
                            <td className="px-4 py-3 font-medium text-foreground-800">{m.modelId}</td>
                            <td className="px-4 py-3 tabular-nums">{formatCompact(m.replies)}</td>
                            <td className="px-4 py-3 tabular-nums">{formatPercent(m.failedShare)}</td>
                            <td className="px-4 py-3 tabular-nums">{formatPercent(m.stoppedShare)}</td>
                            <td className="px-4 py-3 tabular-nums">{formatMs(m.latencyP50Ms)} / {formatMs(m.latencyP95Ms)}</td>
                            <td className="px-4 py-3 tabular-nums">{formatMs(m.ttftP50Ms)} / {formatMs(m.ttftP95Ms)}</td>
                            <td className="px-4 py-3 tabular-nums">{formatCompact(m.promptTokens)} / {formatCompact(m.completionTokens)}</td>
                            <td className="px-4 py-3 tabular-nums">
                                {formatPercent(m.thumbsUpShare)}
                                <span className="ml-1 text-xs text-foreground-500">({m.up}↑ {m.down}↓)</span>
                            </td>
                        </tr>
                    ))}
                </tbody>
            </table>
        </Surface>
    );
}
