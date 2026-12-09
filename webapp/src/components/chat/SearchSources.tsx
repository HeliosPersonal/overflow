'use client';

import {Spinner} from "@heroui/react";
import {Globe} from "lucide-react";
import type {SearchStep} from "@/lib/chat/streamReducer";
import type {ChatSource} from "@/lib/types/chat";

function hostOf(url: string): string {
    try {
        return new URL(url).hostname.replace(/^www\./, "");
    } catch {
        return url;
    }
}

/** Only http(s) URLs are rendered as links; anything else (javascript:, data:, …) is shown as plain text. */
function isHttpUrl(url: string): boolean {
    try {
        const protocol = new URL(url).protocol;
        return protocol === "http:" || protocol === "https:";
    } catch {
        return false;
    }
}

/** Live progress lines shown above a streaming reply. Text only: queries come from the model. */
export function SearchProgress({steps}: {steps: SearchStep[]}) {
    if (steps.length === 0) return null;
    return (
        <ul className="mb-2 flex flex-col gap-1 text-sm text-foreground-600" aria-label="Web search">
            {steps.map(step => (
                <li key={step.id} className="flex items-center gap-2">
                    {step.status === "running"
                        ? <Spinner size="sm" className="motion-reduce:animate-none"/>
                        : <Globe className="h-4 w-4" aria-hidden/>}
                    <span>
                        {step.status === "running" && `Searching: ${step.query}…`}
                        {step.status === "done" && `Searched: ${step.query} (${step.sources.length} ${step.sources.length === 1 ? "result" : "results"})`}
                        {step.status === "failed" && `Search unavailable: ${step.query}`}
                    </span>
                </li>
            ))}
        </ul>
    );
}

/** Collapsible list of the stored sources; numbering matches the [n] citations in the reply. */
export function SourcesList({sources, queries}: {sources: ChatSource[] | null; queries: string[] | null}) {
    if (!sources || sources.length === 0) return null;
    return (
        <details className="mt-3 text-sm text-foreground-600">
            <summary className="cursor-pointer select-none">
                Sources ({sources.length}){queries && queries.length > 0 ? ` · ${queries.join(", ")}` : ""}
            </summary>
            <ol className="mt-2 flex flex-col gap-1.5">
                {sources.map((s, i) => (
                    <li key={s.url} className="flex gap-2">
                        <span className="tabular-nums">[{i + 1}]</span>
                        {isHttpUrl(s.url) ? (
                            <a href={s.url} target="_blank" rel="noopener noreferrer" className="min-w-0 text-primary hover:underline">
                                <span className="break-words">{s.title}</span>
                                <span className="ml-1.5 text-foreground-500">{hostOf(s.url)}</span>
                            </a>
                        ) : (
                            <span className="min-w-0 break-words">{s.title}</span>
                        )}
                    </li>
                ))}
            </ol>
        </details>
    );
}
