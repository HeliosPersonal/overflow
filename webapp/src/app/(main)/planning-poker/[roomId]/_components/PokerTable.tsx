'use client';

import {useMemo} from "react";
import type {PlanningPokerParticipant, PlanningPokerRoom} from "@/lib/types";
import type {SceneDimensions} from "./room-constants";
import {computeSeats} from "./seat-layout";
import CenterTable from "./CenterTable";
import ParticipantSeat from "./ParticipantSeat";

export {default as SpectatorCard} from "./SpectatorCard";
export {default as NoticeBar} from "./NoticeBar";

// ── PokerTableScene ──────────────────────────────────────────────────────────

export function PokerTableScene({participants, viewerParticipantId, isVoting, isRevealed, isModerator, isArchived, hasAnyVotes, allVoted, actionLoading, onReveal, onRevote, onReset, hasTasks, room, scene}: {
    participants: PlanningPokerParticipant[];
    viewerParticipantId: string;
    isVoting: boolean;
    isRevealed: boolean;
    isModerator: boolean;
    isArchived: boolean;
    hasAnyVotes: boolean;
    allVoted: boolean;
    actionLoading: string | null;
    onReveal: () => void;
    onRevote: () => void;
    onReset: () => void;
    hasTasks: boolean;
    room: PlanningPokerRoom;
    scene: SceneDimensions;
}) {
    const {orbitRx, orbitRy} = scene;

    const seats = useMemo(
        () => computeSeats(participants, orbitRx, orbitRy),
        [participants, orbitRx, orbitRy],
    );

    if (participants.length === 0) {
        return (
            <div className="flex flex-col items-center py-6">
                <p className="text-sm text-foreground-600">No active voters yet</p>
            </div>
        );
    }

    return (
        <div className="absolute inset-0">
            <CenterTable
                room={room} hasTasks={hasTasks} isModerator={isModerator} isArchived={isArchived}
                isVoting={isVoting} isRevealed={isRevealed} hasAnyVotes={hasAnyVotes} allVoted={allVoted}
                actionLoading={actionLoading} onReveal={onReveal} onRevote={onRevote} onReset={onReset} scene={scene}
            />
            {seats.map(({participant: p, ox, oy, nx, ny, deg}, i) => (
                <ParticipantSeat
                    key={p.participantId} participant={p}
                    ox={ox} oy={oy} nx={nx} ny={ny} deg={deg} index={i}
                    isViewer={p.participantId === viewerParticipantId}
                    isRevealed={isRevealed} scene={scene}
                />
            ))}
        </div>
    );
}
