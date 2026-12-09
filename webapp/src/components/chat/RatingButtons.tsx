'use client';

import {useState} from "react";
import {ThumbsDown, ThumbsUp} from "lucide-react";
import clsx from "clsx";
import {rateMessage} from "@/lib/actions/chat-actions";
import {errorToast} from "@/lib/toast";
import type {ChatRating} from "@/lib/types/chat";

export default function RatingButtons({messageId, rating}: {messageId: string; rating: ChatRating | null}) {
    const [local, setLocal] = useState<ChatRating | null>(rating);
    const [seen, setSeen] = useState(rating);
    if (seen !== rating) { setSeen(rating); setLocal(rating); } // server value changed after a refresh

    async function rate(value: ChatRating) {
        const next = local === value ? null : value; // clicking the active rating clears it
        const previous = local;
        setLocal(next);
        const {error} = await rateMessage(messageId, next);
        if (error) { setLocal(previous); errorToast(error); }
    }

    const cls = (active: boolean) => clsx(
        "rounded-lg p-1.5 transition-colors hover:bg-content3",
        active ? "text-primary" : "text-foreground-600",
    );

    return (
        <>
            <button type="button" aria-label="Good response" aria-pressed={local === "up"} className={cls(local === "up")} onClick={() => rate("up")}>
                <ThumbsUp className="h-4 w-4"/>
            </button>
            <button type="button" aria-label="Bad response" aria-pressed={local === "down"} className={cls(local === "down")} onClick={() => rate("down")}>
                <ThumbsDown className="h-4 w-4"/>
            </button>
        </>
    );
}
