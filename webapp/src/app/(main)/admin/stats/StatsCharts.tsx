'use client';

import type React from "react";
import {
    Bar, BarChart, CartesianGrid, Cell, Legend, Line, LineChart, Pie, PieChart,
    ResponsiveContainer, Tooltip, XAxis, YAxis,
} from "recharts";
import {Surface} from "@/components/ui/Surface";
import {CHART} from "@/lib/stats/chartColors";
import {formatCompact} from "@/lib/stats/format";
import type {AdminOverview} from "@/lib/schemas/chat-stats";

const tooltipStyle = {
    backgroundColor: CHART.tooltipBg,
    border: "none",
    borderRadius: 12,
    color: CHART.tooltipText,
};

function ChartCard({title, children}: { title: string; children: React.ReactNode }) {
    return (
        <Surface className="p-4">
            <h2 className="mb-3 text-sm font-semibold text-foreground-700">{title}</h2>
            <div className="h-64">{children}</div>
        </Surface>
    );
}

const tick = {fill: CHART.axis, fontSize: 12};
const shortDate = (d: string) => d.slice(5);

export default function StatsCharts({overview}: { overview: AdminOverview }) {
    return (
        <div className="grid grid-cols-1 gap-4 xl:grid-cols-2">
            <ChartCard title="Daily active users and messages">
                <ResponsiveContainer width="100%" height="100%">
                    <LineChart data={overview.daily}>
                        <CartesianGrid stroke={CHART.grid} strokeDasharray="3 3"/>
                        <XAxis dataKey="date" tickFormatter={shortDate} tick={tick}/>
                        <YAxis allowDecimals={false} tick={tick}/>
                        <Tooltip contentStyle={tooltipStyle}/>
                        <Legend/>
                        <Line type="monotone" dataKey="activeUsers" name="Active users" stroke={CHART.series[0]} dot={false} strokeWidth={2}/>
                        <Line type="monotone" dataKey="messages" name="Messages" stroke={CHART.series[1]} dot={false} strokeWidth={2}/>
                    </LineChart>
                </ResponsiveContainer>
            </ChartCard>

            <ChartCard title="Tokens per day">
                <ResponsiveContainer width="100%" height="100%">
                    <BarChart data={overview.daily}>
                        <CartesianGrid stroke={CHART.grid} strokeDasharray="3 3"/>
                        <XAxis dataKey="date" tickFormatter={shortDate} tick={tick}/>
                        <YAxis tickFormatter={formatCompact} tick={tick}/>
                        <Tooltip contentStyle={tooltipStyle} formatter={(v) => formatCompact(Number(v))}/>
                        <Legend/>
                        <Bar dataKey="promptTokens" name="Prompt" stackId="tokens" fill={CHART.series[0]}/>
                        <Bar dataKey="completionTokens" name="Completion" stackId="tokens" fill={CHART.series[2]}/>
                    </BarChart>
                </ResponsiveContainer>
            </ChartCard>

            <ChartCard title="Model distribution (replies)">
                {overview.modelShare.length === 0 ? (
                    <p className="flex h-full items-center justify-center text-sm text-foreground-500">No data yet</p>
                ) : (
                    <ResponsiveContainer width="100%" height="100%">
                        <PieChart>
                            <Tooltip contentStyle={tooltipStyle}/>
                            <Legend/>
                            <Pie data={overview.modelShare} dataKey="messages" nameKey="modelId" innerRadius={50} outerRadius={90} stroke="none">
                                {overview.modelShare.map((m, i) => (
                                    <Cell key={m.modelId} fill={CHART.series[i % CHART.series.length]}/>
                                ))}
                            </Pie>
                        </PieChart>
                    </ResponsiveContainer>
                )}
            </ChartCard>
        </div>
    );
}
