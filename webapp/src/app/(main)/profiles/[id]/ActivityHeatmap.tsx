import {buildHeatmap, type HeatmapLevel} from "@/lib/stats/heatmap";
import type {DailyCount} from "@/lib/schemas/chat-stats";

const LEVEL_CLASS: Record<HeatmapLevel, string> = {
    0: "bg-content3",
    1: "bg-primary/25",
    2: "bg-primary/45",
    3: "bg-primary/70",
    4: "bg-primary",
};

export default function ActivityHeatmap({daily, endDate}: { daily: DailyCount[]; endDate: string }) {
    const columns = buildHeatmap(daily, endDate);

    return (
        <div className="overflow-x-auto pb-1">
            <div className="flex w-max gap-1" role="img" aria-label="Chat activity per day over the last year">
                {columns.map((column, w) => (
                    <div key={w} className="flex flex-col gap-1">
                        {column.map((cell, d) =>
                            cell ? (
                                <div
                                    key={d}
                                    title={`${cell.date}: ${cell.messages} ${cell.messages === 1 ? "message" : "messages"}`}
                                    className={`h-3 w-3 rounded-sm ${LEVEL_CLASS[cell.level]}`}
                                />
                            ) : (
                                <div key={d} className="h-3 w-3"/>
                            ),
                        )}
                    </div>
                ))}
            </div>
        </div>
    );
}
