import {useEffect, useState} from "react";
import type {useRouter} from "next/navigation";
import {createGuestAndSignIn} from "@/lib/auth/create-guest";
import type {PlanningPokerRoom} from "@/lib/types";
import {addToast} from '@/lib/toast';
import {generateRandomAvatarJson, parseErrorMessage} from "../_components";

type Args = {
    roomId: string;
    isAuthenticated: boolean;
    router: ReturnType<typeof useRouter>;
    updateRoom: (room: PlanningPokerRoom) => void;
    setJoinedOnce: (joined: boolean) => void;
};

/** Joins the room on mount; falls back to the guest name/avatar gate for unauthenticated users. */
export function useRoomJoin({roomId, isAuthenticated, router, updateRoom, setJoinedOnce}: Args) {
    const [needsGuestName, setNeedsGuestName] = useState(false);
    const [guestName, setGuestName] = useState('');
    const [avatarJson, setAvatarJson] = useState<string | null>(generateRandomAvatarJson);
    const [joinLoading, setJoinLoading] = useState(false);
    const [initialLoading, setInitialLoading] = useState(true);

    // Bootstrap: try to join room on mount
    useEffect(() => {
        if (!roomId) return;

        async function bootstrap() {
            try {
                if (isAuthenticated) {
                    await fetch('/api/estimation/claim-guest', {method: 'POST'}).catch(() => {});
                }

                const res = await fetch(`/api/estimation/rooms/${roomId}/join`, {
                    method: 'POST',
                    headers: {'Content-Type': 'application/json'},
                    body: JSON.stringify({}),
                });

                if (res.ok) {
                    const data = await res.json();
                    updateRoom(data);
                    setJoinedOnce(true);
                } else if (res.status === 400) {
                    const errBody = await res.json().catch(() => null);
                    const errMsg = parseErrorMessage(errBody, '');
                    const isArchived = typeof errMsg === 'string' && errMsg.toLowerCase().includes('archived');

                    if (isArchived) {
                        const getRes = await fetch(`/api/estimation/rooms/${roomId}`);
                        if (getRes.ok) {
                            updateRoom(await getRes.json());
                            setJoinedOnce(true);
                        } else {
                            addToast({title: 'Room is archived', color: 'warning'});
                            router.push('/planning-poker');
                        }
                    } else if (!isAuthenticated) {
                        setNeedsGuestName(true);
                    } else {
                        addToast({title: errMsg || 'Failed to join room', color: 'danger'});
                    }
                } else if (res.status === 404) {
                    addToast({title: 'Room not found', color: 'danger'});
                    router.push('/planning-poker');
                } else {
                    addToast({title: 'Failed to join room', color: 'danger'});
                }
            } catch {
                addToast({title: 'Network error', color: 'danger'});
            } finally {
                setInitialLoading(false);
            }
        }

        void bootstrap();
    }, [roomId, isAuthenticated, router, updateRoom, setJoinedOnce]);

    async function handleGuestJoin() {
        if (!guestName.trim()) return;
        setJoinLoading(true);
        try {
            const result = await createGuestAndSignIn(guestName, avatarJson ?? undefined);
            if (!result.ok) {
                addToast({title: result.error, color: 'danger'});
                setJoinLoading(false);
                return;
            }

            const joinRes = await fetch(`/api/estimation/rooms/${roomId}/join`, {
                method: 'POST',
                headers: {'Content-Type': 'application/json'},
                body: JSON.stringify({displayName: guestName.trim()}),
            });

            if (joinRes.ok) {
                updateRoom(await joinRes.json());
                setJoinedOnce(true);
                setNeedsGuestName(false);
                router.refresh();
            } else {
                const errBody = await joinRes.json().catch(() => null);
                addToast({title: parseErrorMessage(errBody, 'Failed to join room'), color: 'danger'});
            }
        } catch {
            addToast({title: 'Network error', color: 'danger'});
        } finally {
            setJoinLoading(false);
        }
    }

    return {
        needsGuestName, guestName, setGuestName, avatarJson, setAvatarJson,
        joinLoading, initialLoading, handleGuestJoin,
    };
}
