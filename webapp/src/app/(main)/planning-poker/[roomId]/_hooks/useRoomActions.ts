import {useCallback, useState, type RefObject} from "react";
import type {useRouter} from "next/navigation";
import type {PlanningPokerRoom} from "@/lib/types";
import {addToast} from '@/lib/toast';
import {generateNextTaskName, parseErrorMessage} from "../_components";

type Args = {
    roomId: string;
    room: PlanningPokerRoom | null;
    router: ReturnType<typeof useRouter>;
    updateRoom: (room: PlanningPokerRoom) => void;
    hasLeftRef: RefObject<boolean>;
};

/** All room mutations (votes, rounds, tasks, mode, title, leave/archive) plus their loading/optimistic state. */
export function useRoomActions({roomId, room, router, updateRoom, hasLeftRef}: Args) {
    const [actionLoading, setActionLoading] = useState<string | null>(null);
    const [optimisticVote, setOptimisticVote] = useState<string | null | undefined>(undefined);
    const [editingTitle, setEditingTitle] = useState(false);
    const [titleDraft, setTitleDraft] = useState('');

    // ── Mutation helpers ──────────────────────────────────────────────────

    const performAction = useCallback(async (
        actionName: string, url: string, method: string = 'POST', body?: unknown,
    ) => {
        setActionLoading(actionName);
        try {
            const res = await fetch(url, {
                method,
                headers: {'Content-Type': 'application/json'},
                ...(body !== undefined ? {body: JSON.stringify(body)} : {}),
            });
            if (res.ok) {
                const ct = res.headers.get('content-type');
                if (ct?.includes('application/json')) {
                    updateRoom(await res.json());
                }
            } else {
                const err = await res.json().catch(() => null);
                addToast({title: parseErrorMessage(err, `${actionName} failed`), color: 'danger'});
            }
        } catch {
            addToast({title: `${actionName} failed`, color: 'danger'});
        } finally {
            setActionLoading(null);
        }
    }, [updateRoom]);

    // Drop the optimistic vote once the server state for the vote / round changes.
    // Adjusting state during render (instead of in an effect) avoids a cascading render.
    const serverVoteKey = room ? `${room.viewer?.selectedVote ?? ''}|${room.roundNumber}` : null;
    const [prevServerVoteKey, setPrevServerVoteKey] = useState(serverVoteKey);
    if (prevServerVoteKey !== serverVoteKey) {
        setPrevServerVoteKey(serverVoteKey);
        if (room) setOptimisticVote(undefined);
    }

    function updateViewerVoteOptimistically(hasVoted: boolean) {
        if (!room) return;
        updateRoom({
            ...room,
            participants: room.participants.map(p =>
                p.participantId === room.viewer.participantId ? {...p, hasVoted} : p
            ),
        });
    }

    async function handleVote(value: string) {
        setOptimisticVote(value);
        updateViewerVoteOptimistically(true);
        await performAction('Vote', `/api/estimation/rooms/${roomId}/votes`, 'POST', {value});
    }

    async function handleClearVote() {
        setOptimisticVote(null);
        updateViewerVoteOptimistically(false);
        await performAction('Clear vote', `/api/estimation/rooms/${roomId}/votes`, 'DELETE');
    }

    async function handleReveal() {
        await performAction('Reveal', `/api/estimation/rooms/${roomId}/reveal`);
    }

    const hasTasks = room?.tasks && room.tasks.length > 0;

    async function handleReset() {
        if (hasTasks && room && room.roundNumber >= room.tasks!.length) {
            const newTaskName = generateNextTaskName(room.tasks!);
            await saveTasksToServer([...room.tasks!, newTaskName]);
        }
        await performAction('Reset', `/api/estimation/rooms/${roomId}/reset`);
    }

    async function handleRevote(roundNumber?: number) {
        setActionLoading('Revote');
        try {
            const res = await fetch(`/api/estimation/rooms/${roomId}/revote`, {
                method: 'POST',
                headers: {'Content-Type': 'application/json'},
                body: JSON.stringify({roundNumber: roundNumber ?? null}),
            });
            if (res.ok) {
                updateRoom(await res.json());
                setOptimisticVote(undefined);
            } else {
                const err = await res.json().catch(() => null);
                addToast({title: parseErrorMessage(err, 'Revote failed'), color: 'danger'});
            }
        } catch {
            addToast({title: 'Revote failed', color: 'danger'});
        } finally {
            setActionLoading(null);
        }
    }

    // ── Task management ──────────────────────────────────────────────────

    async function saveTasksToServer(tasks: string[]) {
        setActionLoading('Tasks');
        try {
            const res = await fetch(`/api/estimation/rooms/${roomId}/tasks`, {
                method: 'PUT',
                headers: {'Content-Type': 'application/json'},
                body: JSON.stringify({tasks}),
            });
            if (res.ok) {
                updateRoom(await res.json());
            } else {
                const err = await res.json().catch(() => null);
                addToast({title: parseErrorMessage(err, 'Failed to update tasks'), color: 'danger'});
            }
        } catch {
            addToast({title: 'Failed to update tasks', color: 'danger'});
        } finally {
            setActionLoading(null);
        }
    }

    async function handleAddTask() {
        if (!room) return;
        const currentTasks = room.tasks ?? [];
        await saveTasksToServer([...currentTasks, generateNextTaskName(currentTasks)]);
    }

    async function handleDeleteTask(index: number) {
        if (!room?.tasks) return;
        if (index + 1 === room.roundNumber) return;
        await saveTasksToServer(room.tasks.filter((_, i) => i !== index));
    }

    async function handleEditTask(index: number, newName: string) {
        if (!room?.tasks) return;
        const trimmed = newName.trim();
        if (!trimmed || trimmed === room.tasks[index]) return;
        await saveTasksToServer(room.tasks.map((t, i) => i === index ? trimmed : t));
    }

    async function handleEnableTasks() {
        if (!room) return;
        const tasks: string[] = [];
        for (let i = 0; i < room.roundNumber; i++) {
            const h = room.roundHistory.find(h => h.roundNumber === i + 1);
            tasks.push(h?.taskName ?? `Task ${i + 1}`);
        }
        await saveTasksToServer(tasks);
    }

    async function handleDisableTasks() {
        if (room) await saveTasksToServer([]);
    }

    async function handleArchive() {
        await performAction('Archive', `/api/estimation/rooms/${roomId}/archive`);
        hasLeftRef.current = true;
        router.push('/planning-poker');
    }

    async function handleModeToggle() {
        if (!room) return;
        const newMode = !room.viewer.isSpectator;
        if (newMode) {
            updateRoom({
                ...room,
                viewer: {...room.viewer, isSpectator: true, selectedVote: null},
            });
        }
        await performAction('Mode', `/api/estimation/rooms/${roomId}/mode`, 'POST', {isSpectator: newMode});
    }

    async function handleLeave() {
        if (!hasLeftRef.current) {
            hasLeftRef.current = true;
            fetch(`/api/estimation/rooms/${roomId}/leave`, {method: 'POST'}).catch(() => {});
        }
        router.push('/planning-poker');
    }

    const roomLink = typeof window !== 'undefined'
        ? `${window.location.origin}/planning-poker/${roomId}` : room?.canonicalUrl ?? '';

    function copyToClipboard(text: string, label: string) {
        navigator.clipboard.writeText(text).then(() => addToast({title: `${label} copied!`, color: 'success'}));
    }

    function startEditingTitle() {
        if (!room) return;
        setTitleDraft(room.title);
        setEditingTitle(true);
    }

    async function handleRename() {
        const trimmed = titleDraft.trim();
        if (!trimmed || trimmed === room?.title) {
            setEditingTitle(false);
            return;
        }
        await performAction('Rename', `/api/estimation/rooms/${roomId}/title`, 'PUT', {title: trimmed});
        setEditingTitle(false);
    }

    return {
        actionLoading, optimisticVote, hasTasks, roomLink,
        editingTitle, setEditingTitle, titleDraft, setTitleDraft, startEditingTitle,
        handleVote, handleClearVote, handleReveal, handleReset, handleRevote,
        handleAddTask, handleDeleteTask, handleEditTask, handleEnableTasks, handleDisableTasks,
        handleArchive, handleModeToggle, handleLeave, handleRename, copyToClipboard,
    };
}
