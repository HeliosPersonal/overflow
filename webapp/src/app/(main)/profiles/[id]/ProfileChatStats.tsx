import {Surface} from "@/components/ui/Surface";
import ActivityHeatmap from "./ActivityHeatmap";
import {formatCompact} from "@/lib/stats/format";
import type {MyChatStats} from "@/lib/schemas/chat-stats";

function Tile({label, value}: { label: string; value: string }) {
    return (
        <Surface level={3} variant="sunken" className="px-4 py-3">
            <div className="text-xs font-medium uppercase tracking-wide text-foreground-600">{label}</div>
            <div className="mt-1 truncate text-xl font-bold text-foreground-800" title={value}>{value}</div>
        </Surface>
    );
}

export default function ProfileChatStats({stats}: { stats: MyChatStats }) {
    const {totals} = stats;
    const endDate = new Date().toISOString().slice(0, 10);

    return (
        <div className="flex flex-col gap-4">
            <h2 className="text-lg font-semibold text-foreground-800">Chat activity</h2>
            {totals.messages === 0 && totals.topics === 0 ? (
                <p className="text-sm text-foreground-500">No chats yet. Start one from the Chat page.</p>
            ) : (
                <>
                    <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
                        <Tile label="Chats" value={formatCompact(totals.topics)}/>
                        <Tile label="Messages" value={formatCompact(totals.messages)}/>
                        <Tile label="Tokens" value={formatCompact(totals.promptTokens + totals.completionTokens)}/>
                        <Tile label="Favourite model" value={stats.favouriteModel ?? "—"}/>
                    </div>
                    <ActivityHeatmap daily={stats.daily} endDate={endDate}/>
                    <p className="text-xs text-foreground-500">
                        {totals.activeDays} active {totals.activeDays === 1 ? "day" : "days"} in the last year
                    </p>
                </>
            )}
        </div>
    );
}
