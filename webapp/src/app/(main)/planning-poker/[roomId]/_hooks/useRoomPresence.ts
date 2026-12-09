import {useEffect, useRef} from "react";
import {setActiveRoom} from "@/lib/hooks/useActiveRoom";

/**
 * Tracks the active room globally (so sign-out can leave first) and sends a leave beacon on
 * tab close / navigation away. Returns a ref that is `true` once the leave has been sent.
 */
export function useRoomPresence(roomId: string, joinedOnce: boolean) {
    const hasLeftRef = useRef(false);

    // Track active room globally so sign-out can leave before session dies
    useEffect(() => {
        if (joinedOnce) {
            setActiveRoom(roomId);
            return () => setActiveRoom(null);
        }
    }, [joinedOnce, roomId]);

    // Leave on tab close / external navigation
    useEffect(() => {
        if (!joinedOnce) return;
        const leaveUrl = `/api/estimation/rooms/${roomId}/leave`;

        function handlePageLeave() {
            if (hasLeftRef.current) return;
            hasLeftRef.current = true;
            navigator.sendBeacon(leaveUrl);
        }

        window.addEventListener('pagehide', handlePageLeave);
        window.addEventListener('beforeunload', handlePageLeave);
        return () => {
            window.removeEventListener('pagehide', handlePageLeave);
            window.removeEventListener('beforeunload', handlePageLeave);
            if (!hasLeftRef.current) {
                hasLeftRef.current = true;
                navigator.sendBeacon(leaveUrl);
            }
        };
    }, [joinedOnce, roomId]);

    return hasLeftRef;
}
