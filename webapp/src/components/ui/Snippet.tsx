'use client';

import {useState} from 'react';
import {Check, Copy} from 'lucide-react';
import {Button} from './Button';

/**
 * Read-only code block with a copy button. HeroUI v3 dropped `Snippet`, so this is the small
 * local replacement (pre + copy-to-clipboard).
 */
export default function Snippet({children, className = ''}: {children: string; className?: string}) {
    const [copied, setCopied] = useState(false);

    async function handleCopy() {
        await navigator.clipboard.writeText(children);
        setCopied(true);
        setTimeout(() => setCopied(false), 1500);
    }

    return (
        <div className={`relative w-full rounded-xl bg-default-100 px-3 py-2 ${className}`}>
            <pre className="text-sm text-wrap whitespace-pre-wrap break-all pr-10">{children}</pre>
            <Button
                isIconOnly
                size="sm"
                variant="ghost"
                aria-label={copied ? 'Copied' : 'Copy to clipboard'}
                onPress={handleCopy}
                className="absolute top-1.5 right-1.5"
            >
                {copied ? <Check className="h-4 w-4"/> : <Copy className="h-4 w-4"/>}
            </Button>
        </div>
    );
}
