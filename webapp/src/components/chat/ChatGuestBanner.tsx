'use client';

import {LinkButton} from "@/components/ui/Button";
import {Surface} from "@/components/ui/Surface";

/** Shown when the backend answers 403: guests must upgrade to a full account before using chat. */
export default function ChatGuestBanner({userId}: {userId?: string}) {
    const href = userId ? `/profiles/${userId}` : "/";
    return (
        <Surface level={2} className="flex flex-col items-start gap-3 p-4 sm:flex-row sm:items-center sm:justify-between">
            <div>
                <h2 className="font-semibold text-foreground-800">Upgrade your account to use chat</h2>
                <p className="text-sm text-foreground-500">Chat is available to registered accounts. Guest accounts can still use Planning Poker.</p>
            </div>
            <LinkButton href={href} variant="primary">Upgrade account</LinkButton>
        </Surface>
    );
}
