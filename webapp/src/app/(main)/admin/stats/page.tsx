import {getAdminModels, getAdminOverview} from "@/lib/actions/stats-actions";
import {formatCompact} from "@/lib/stats/format";
import {Surface} from "@/components/ui/Surface";
import DaysFilter from "./DaysFilter";
import StatsCharts from "./StatsCharts";
import ModelsTable from "./ModelsTable";

type SearchParams = Promise<{days?: string}>;

export default async function AdminStatsPage({searchParams}: {searchParams: SearchParams}) {
    const {days: raw} = await searchParams;
    const parsed = Number(raw);
    const days = [7, 30, 90].includes(parsed) ? parsed : 30;

    const [overview, models] = await Promise.all([getAdminOverview(days), getAdminModels(days)]);

    if (overview.error || !overview.data) {
        return <p className="text-sm text-foreground-600">{overview.error?.message ?? "Statistics are unavailable."}</p>;
    }

    const o = overview.data;
    const totals = [
        {label: "Messages", value: formatCompact(o.totalMessages)},
        {label: "Chats created", value: formatCompact(o.totalTopics)},
        {label: "Tokens", value: formatCompact(o.totalTokens)},
    ];

    return (
        <div className="flex flex-col gap-4">
            <div className="flex flex-wrap items-center justify-between gap-3">
                <h2 className="text-lg font-semibold text-foreground-800">Chat statistics, last {days} days</h2>
                <DaysFilter days={days}/>
            </div>
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
                {totals.map(t => (
                    <Surface key={t.label} className="px-4 py-3">
                        <div className="text-xs font-medium uppercase tracking-wide text-foreground-500">{t.label}</div>
                        <div className="mt-1 text-2xl font-bold text-foreground-800">{t.value}</div>
                    </Surface>
                ))}
            </div>
            <StatsCharts overview={o}/>
            <h2 className="text-lg font-semibold text-foreground-800">Models</h2>
            {models.data
                ? <ModelsTable models={models.data}/>
                : <p className="text-sm text-foreground-600">{models.error?.message ?? "Model statistics are unavailable."}</p>}
        </div>
    );
}
