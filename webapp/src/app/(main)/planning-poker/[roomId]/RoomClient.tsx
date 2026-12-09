'use client';

import {useRef, useState} from "react";
import {useRouter} from "next/navigation";
import {useRoomWebSocket} from "@/lib/hooks/useRoomWebSocket";

import {
    GuestNameGate, RoomHeader, CardPicker,
    CompactEstimationStrip, RoomSidebar,
    PokerTableScene, SpectatorCard, NoticeBar,
    FULL_PAGE_CENTER, useSceneSize,
} from "./_components";
import {useRoomPresence} from "./_hooks/useRoomPresence";
import {useRoomJoin} from "./_hooks/useRoomJoin";
import {useRoomActions} from "./_hooks/useRoomActions";
import LoadingSpinner from '@/components/ui/LoadingSpinner';

export default function RoomClient({roomId, isAuthenticated}: {
    roomId: string;
    isAuthenticated: boolean;
}) {
    const router = useRouter();

    const [joinedOnce, setJoinedOnce] = useState(false);
    const [sidebarOpen, setSidebarOpen] = useState(false);

    const sceneContainerRef = useRef<HTMLDivElement>(null);
    const scene = useSceneSize(sceneContainerRef);

    const {room, status: wsStatus, updateRoom} = useRoomWebSocket(joinedOnce ? roomId : null);

    const hasLeftRef = useRoomPresence(roomId, joinedOnce);
    const join = useRoomJoin({roomId, isAuthenticated, router, updateRoom, setJoinedOnce});
    const actions = useRoomActions({roomId, room, router, updateRoom, hasLeftRef});
    const {hasTasks, actionLoading} = actions;

    // ── Loading / gate states ────────────────────────────────────────────

    if (join.initialLoading) {
        return (
            <div className={`${FULL_PAGE_CENTER} py-20`}>
                <LoadingSpinner size="lg" label="Loading room..."/>
            </div>
        );
    }

    if (join.needsGuestName) {
        return (
            <GuestNameGate
                roomId={roomId} guestName={join.guestName} onGuestNameChange={join.setGuestName}
                avatarJson={join.avatarJson} onAvatarChange={join.setAvatarJson} joinLoading={join.joinLoading}
                onJoin={join.handleGuestJoin}
                onNavigateToLogin={() =>
                    router.push(`/login?callbackUrl=${encodeURIComponent(`/planning-poker/${roomId}`)}`)
                }
            />
        );
    }

    if (!room) {
        return (
            <div className={`${FULL_PAGE_CENTER} py-20`}>
                <LoadingSpinner size="lg" label="Connecting..."/>
            </div>
        );
    }

    // ── Room UI ──────────────────────────────────────────────────────────

    const isModerator = room.viewer.isModerator;
    const isSpectator = room.viewer.isSpectator;
    const isVoting = room.status === 'Voting';
    const isRevealed = room.status === 'Revealed';
    const isArchived = room.status === 'Archived';

    const viewerInList = room.participants.find(p => p.participantId === room.viewer.participantId);
    const serverSaysNoVote = viewerInList && !viewerInList.hasVoted && !viewerInList.isSpectator && isVoting;
    const {optimisticVote} = actions;
    const effectiveVote = serverSaysNoVote
        ? (optimisticVote !== undefined ? optimisticVote : null)
        : (optimisticVote !== undefined ? optimisticVote : room.viewer.selectedVote);

    const activeParticipants = room.participants.filter(p => !p.isSpectator && p.isPresent);
    const spectators = room.participants.filter(p => p.isSpectator && p.isPresent);
    const votedCount = activeParticipants.filter(p => p.hasVoted).length;
    const hasAnyVotes = votedCount > 0;
    const allVoted = votedCount === activeParticipants.length && activeParticipants.length > 0;
    const showCardPicker = !isArchived && !isSpectator && (isVoting || isRevealed);

    return (
        <div className="h-full bg-content1 flex flex-col overflow-hidden">
            <RoomHeader
                room={room} editingTitle={actions.editingTitle} titleDraft={actions.titleDraft}
                onTitleDraftChange={actions.setTitleDraft} onStartEditingTitle={actions.startEditingTitle}
                onRename={actions.handleRename} onCancelEditTitle={() => actions.setEditingTitle(false)}
                isModerator={isModerator} isSpectator={isSpectator} isArchived={isArchived}
                wsStatus={wsStatus} actionLoading={actionLoading} sidebarOpen={sidebarOpen}
                onCopyLink={() => actions.copyToClipboard(actions.roomLink, 'Room link')}
                onModeToggle={actions.handleModeToggle} onArchive={actions.handleArchive}
                onLeave={actions.handleLeave}
                onToggleSidebar={() => setSidebarOpen(o => !o)}
            />

            <div className="flex-1 flex overflow-hidden min-h-0">
                <div className="flex-1 flex flex-col transition-all duration-300 relative min-w-0">
                    <div className="flex-1 flex flex-col min-h-0 overflow-hidden">
                        <div className="shrink-0 px-2 sm:px-4 pt-1 flex justify-center">
                            <div className="w-full max-w-[860px]">
                                <CompactEstimationStrip
                                    room={room} hasTasks={!!hasTasks} isVoting={isVoting} isRevealed={isRevealed}
                                    isArchived={isArchived} activeParticipants={activeParticipants}
                                    votedCount={votedCount} allVoted={allVoted}
                                />
                            </div>
                        </div>

                        <div ref={sceneContainerRef} className="flex-1 min-h-0 relative overflow-hidden">
                            {spectators.length > 0 && <SpectatorCard spectators={spectators} scene={scene}/>}
                            <PokerTableScene
                                participants={activeParticipants} viewerParticipantId={room.viewer.participantId}
                                isVoting={isVoting} isRevealed={isRevealed || isArchived}
                                isModerator={isModerator} isArchived={isArchived}
                                hasAnyVotes={hasAnyVotes} allVoted={allVoted} actionLoading={actionLoading}
                                onReveal={actions.handleReveal} onRevote={() => actions.handleRevote()}
                                onReset={actions.handleReset}
                                hasTasks={!!hasTasks} room={room} scene={scene}
                            />
                            <NoticeBar isSpectator={isSpectator} isArchived={isArchived}/>
                        </div>
                    </div>

                    <CardPicker
                        visible={showCardPicker} deckValues={room?.deck.values ?? []}
                        effectiveVote={effectiveVote} isVoting={isVoting}
                        onVote={actions.handleVote} onClearVote={actions.handleClearVote}
                    />
                </div>

                <RoomSidebar
                    open={sidebarOpen}
                    onClose={() => setSidebarOpen(false)}
                    panel={{
                        room, isModerator, isArchived, hasTasks: !!hasTasks, actionLoading,
                        onAddTask: actions.handleAddTask, onDeleteTask: actions.handleDeleteTask,
                        onEditTask: actions.handleEditTask, onEnableTasks: actions.handleEnableTasks,
                        onDisableTasks: actions.handleDisableTasks,
                        onRevoteTask: (rn) => actions.handleRevote(rn),
                    }}
                />
            </div>
        </div>
    );
}
