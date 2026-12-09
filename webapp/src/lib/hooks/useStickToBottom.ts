import {useCallback, useEffect, useRef} from "react";
import {isNearBottom} from "@/lib/chat/scroll";

/** Auto-scrolls a container to the bottom on `dep` changes, but only while the user is already near the bottom. */
export function useStickToBottom(dep: unknown) {
    const ref = useRef<HTMLDivElement>(null);
    const stick = useRef(true);

    const onScroll = useCallback(() => {
        const el = ref.current;
        if (el) stick.current = isNearBottom(el);
    }, []);
    const forceStick = useCallback(() => { stick.current = true; }, []);

    useEffect(() => {
        const el = ref.current;
        if (el && stick.current) el.scrollTop = el.scrollHeight;
    }, [dep]);

    return {ref, onScroll, forceStick};
}
