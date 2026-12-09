'use client';

import {useEffect, useState} from "react";
import {Cpu} from "lucide-react";
import {Surface} from "@/components/ui/Surface";
import {getPublicChatStats} from "@/lib/actions/stats-actions";
import type {ModelShare} from "@/lib/schemas/chat-stats";

export default function PopularModels() {
    const [models, setModels] = useState<ModelShare[] | null>(null);
    const [failed, setFailed] = useState(false);

    useEffect(() => {
        getPublicChatStats(7).then(res => {
            if (res.data) setModels(res.data.topModels);
            else setFailed(true);
        });
    }, []);

    const max = models && models.length > 0 ? Math.max(...models.map(m => m.messages)) : 1;

    return (
        <Surface>
            <div className="flex items-center gap-2.5 px-4 pt-4 pb-3">
                <span className="flex h-7 w-7 items-center justify-center rounded-lg bg-primary/10">
                    <Cpu size={16} className="text-primary"/>
                </span>
                <h3 className="text-sm font-semibold tracking-wide text-foreground">Popular models this week</h3>
            </div>
            <div className="flex flex-col gap-3.5 px-4 pb-4">
                {failed ? (
                    <p className="py-2 text-center text-sm text-foreground-500">Could not load data</p>
                ) : models === null ? (
                    Array.from({length: 3}).map((_, i) => (
                        <div key={i} className="h-8 animate-pulse rounded-lg bg-content3"/>
                    ))
                ) : models.length === 0 ? (
                    <p className="py-2 text-center text-sm text-foreground-500">No data yet</p>
                ) : (
                    models.map(m => (
                        <div key={m.modelId}>
                            <div className="mb-1.5 flex items-center justify-between gap-2">
                                <span className="truncate text-sm font-semibold text-foreground-600" title={m.modelId}>{m.modelId}</span>
                                <span className="shrink-0 text-xs font-semibold tabular-nums text-foreground-500">
                                    {m.messages.toLocaleString()}
                                </span>
                            </div>
                            <div className="h-2 w-full overflow-hidden rounded-full bg-content3 shadow-inset-sm">
                                <div className="h-full rounded-full bg-primary/70" style={{width: `${(m.messages / max) * 100}%`}}/>
                            </div>
                        </div>
                    ))
                )}
            </div>
        </Surface>
    );
}
