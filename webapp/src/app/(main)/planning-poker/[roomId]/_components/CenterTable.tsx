import {Eye, RefreshCw} from "lucide-react";
import type {PlanningPokerRoom} from "@/lib/types";
import {type SceneDimensions, ICON_SM} from "./room-constants";
import {getRoundLabel} from "./room-helpers";
import {Button} from '@/components/ui/Button';
import Hint from '@/components/ui/Hint';

export default function CenterTable({room, hasTasks, isModerator, isArchived, isVoting, isRevealed, hasAnyVotes, allVoted, actionLoading, onReveal, onRevote, onReset, scene}: {
    room: PlanningPokerRoom; hasTasks: boolean; isModerator: boolean; isArchived: boolean;
    isVoting: boolean; isRevealed: boolean; hasAnyVotes: boolean; allVoted: boolean;
    actionLoading: string | null; onReveal: () => void; onRevote: () => void; onReset: () => void;
    scene: SceneDimensions;
}) {
    const {centerRx, centerRy, scale} = scene;
    const showRevealButton = isModerator && !isArchived && isVoting;
    const showRevealedActions = isModerator && !isArchived && isRevealed;
    const showWaitingMessage = (!isModerator || isArchived) && isVoting;

    const btnSize = scale >= 0.85 ? 'lg' as const : 'md' as const;
    const revealClass = scale >= 0.85
        ? 'font-bold px-8 h-12 text-base rounded-xl'
        : 'font-bold px-6 h-10 text-sm rounded-lg';

    return (
        <div
            className="absolute bg-gradient-to-br from-content2 via-content2 to-content3/50
                border border-content3/80
                shadow-[0_0_0_1px_rgba(255,255,255,0.04),0_8px_60px_rgba(0,0,0,0.12),0_2px_12px_rgba(0,0,0,0.06)]
                flex flex-col items-center justify-center gap-3"
            style={{
                left: '50%', top: '50%', transform: 'translate(-50%, -50%)',
                width: `${centerRx * 2}px`, height: `${centerRy * 2}px`, borderRadius: '50%',
            }}
        >
            <div className="text-xs font-semibold uppercase tracking-wider text-foreground-400 text-center leading-snug max-w-[70%] break-words">
                {getRoundLabel(room, hasTasks)}
            </div>

            {showRevealButton && (
                <Hint content="No votes yet — at least one participant must vote before revealing"
                         isDisabled={hasAnyVotes} placement="bottom" delay={200}>
                    <span className="inline-block">
                        <Button size={btnSize}
                            onPress={onReveal} isDisabled={!hasAnyVotes} isLoading={actionLoading === 'Reveal'}
                            startContent={!actionLoading ? <Eye className="h-5 w-5"/> : undefined}
                            className={`${revealClass}
                                shadow-lg shadow-primary/25 hover:shadow-xl hover:shadow-primary/35 hover:scale-[1.02]
                                active:scale-95 transition-all duration-200
                                ${allVoted ? 'animate-pulse' : ''}`}>
                            Reveal
                        </Button>
                    </span>
                </Hint>
            )}

            {showRevealedActions && (
                <div className="flex gap-2">
                    <Button variant="secondary" size="md" onPress={onRevote}
                        isLoading={actionLoading === 'Revote'}
                        startContent={<RefreshCw className={ICON_SM}/>}
                        className="bg-warning-soft text-warning-soft-foreground font-semibold px-4 h-9 text-xs">Revote</Button>
                    <Button size="md" onPress={onReset}
                        isLoading={actionLoading === 'Reset'}
                        startContent={<RefreshCw className={ICON_SM}/>}
                        className="bg-secondary text-secondary-foreground font-semibold px-4 h-9 text-xs shadow-md shadow-secondary/20">Next</Button>
                </div>
            )}

            {showWaitingMessage && (
                <span className="text-xs text-foreground-400">Waiting for reveal…</span>
            )}
        </div>
    );
}
