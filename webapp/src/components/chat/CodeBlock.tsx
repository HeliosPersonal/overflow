'use client';

import {useRef, useState, type ReactNode} from "react";
import {Check, Copy} from "lucide-react";
import {Surface} from "@/components/ui/Surface";

/** `<pre>` wrapper for fenced code blocks with a copy button. Highlighting comes from rehype-highlight classes. */
export default function CodeBlock({children}: {children?: ReactNode}) {
    const preRef = useRef<HTMLPreElement>(null);
    const [copied, setCopied] = useState(false);

    async function copy() {
        const text = preRef.current?.textContent ?? "";
        try {
            await navigator.clipboard.writeText(text);
            setCopied(true);
            setTimeout(() => setCopied(false), 1500);
        } catch {
            /* clipboard blocked (insecure context) — nothing to do */
        }
    }

    return (
        <Surface level={3} variant="sunken" rounded="rounded-xl" className="relative my-3 not-prose">
            <button
                type="button"
                onClick={copy}
                aria-label={copied ? "Copied" : "Copy code"}
                className="absolute right-2 top-2 rounded-lg p-1.5 text-foreground-600 transition-colors motion-reduce:transition-none hover:bg-content2 hover:text-foreground-800"
            >
                {copied ? <Check className="h-4 w-4"/> : <Copy className="h-4 w-4"/>}
            </button>
            <pre ref={preRef} className="overflow-x-auto p-4 pr-10 text-sm leading-relaxed text-foreground-800">
                {children}
            </pre>
        </Surface>
    );
}
