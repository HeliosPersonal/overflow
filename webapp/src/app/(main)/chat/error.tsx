'use client'

import {useEffect} from "react";
import {createClientLogger} from "@/lib/client-logger";
import {Button} from "@/components/ui/Button";

const log = createClientLogger('ChatErrorBoundary');

/** Chat-scoped error boundary: renders inside the chat layout so the sidebar stays usable. */
export default function ChatError({error, reset}: {error: Error & {digest?: string}; reset: () => void}) {
    useEffect(() => { log.error('Chat error', error); }, [error]);

    return (
        <div role="alert" className="flex h-full flex-col items-center justify-center gap-4 px-4 text-center">
            <h2 className="text-2xl font-semibold text-foreground-800">Couldn&apos;t load this chat</h2>
            <p className="text-foreground-600">{error.message}</p>
            <Button variant="secondary" onPress={() => reset()}>Try again</Button>
        </div>
    );
}
