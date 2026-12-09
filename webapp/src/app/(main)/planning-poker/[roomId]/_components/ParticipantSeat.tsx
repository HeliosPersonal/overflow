import {Crown} from "lucide-react";
import {motion} from "framer-motion";
import DiceBearAvatar from "@/components/DiceBearAvatar";
import Hint from '@/components/ui/Hint';
import type {PlanningPokerParticipant} from "@/lib/types";
import type {SceneDimensions} from "./room-constants";
import FlipCard from "./FlipCard";

export default function ParticipantSeat({participant: p, ox, oy, nx, ny, deg, index, isViewer, isRevealed, scene}: {
    participant: PlanningPokerParticipant;
    ox: number; oy: number; nx: number; ny: number; deg: number; index: number;
    isViewer: boolean; isRevealed: boolean; scene: SceneDimensions;
}) {
    const {cardW, cardH, avatarSize, cardInward, nameLabelWidth} = scene;

    const cardOx = ox - nx * cardInward;
    const cardOy = oy - ny * cardInward;

    const normDeg = ((deg % 360) + 360) % 360;
    const isTopHalf = normDeg > 0 && normDeg < 180;
    const angRad = (normDeg * Math.PI) / 180;
    const sideWeight = Math.abs(Math.cos(angRad));
    const isLeftSide = normDeg > 90 && normDeg < 270;

    const NAME_GAP = 3;
    const nameOy = isTopHalf ? oy - avatarSize / 2 - 16 - NAME_GAP : oy + avatarSize / 2 + NAME_GAP;

    const hShift = sideWeight * (nameLabelWidth * 0.45);
    const nameOx = isLeftSide
        ? ox - nameLabelWidth / 2 + hShift * 0.1
        : ox + nameLabelWidth / 2 - hShift * 0.1;

    const textAlign = sideWeight > 0.4
        ? (isLeftSide ? 'text-right' : 'text-left')
        : 'text-center';

    return (
        <>
            <motion.div className="absolute"
                style={{left: '50%', top: '50%', width: `${cardW}px`, height: `${cardH}px`,
                    x: cardOx - cardW / 2, y: cardOy - cardH / 2, pointerEvents: 'auto'}}
                initial={{opacity: 0, scale: 0.92}} animate={{opacity: 1, scale: 1}}
                transition={{delay: index * 0.04, type: 'spring', stiffness: 340, damping: 26}}>
                <FlipCard hasVoted={p.hasVoted} isRevealed={isRevealed}
                          revealedVote={p.revealedVote} sizeClass="w-full h-full"/>
            </motion.div>

            <motion.div className="absolute flex items-center justify-center"
                style={{left: '50%', top: '50%', width: `${avatarSize}px`, height: `${avatarSize}px`,
                    x: ox - avatarSize / 2, y: oy - avatarSize / 2, pointerEvents: 'auto'}}
                initial={{opacity: 0, scale: 0.92}} animate={{opacity: 1, scale: 1}}
                transition={{delay: index * 0.04, type: 'spring', stiffness: 340, damping: 26}}>
                <div className="relative w-full h-full">
                    <DiceBearAvatar userId={p.participantId} avatarJson={p.avatarUrl} name={p.displayName}
                        className="w-full h-full" size="sm"
                        borderClass={`transition-[border-color,border-width,box-shadow] duration-300 ${isViewer ? 'border-2 border-primary/60' : 'border border-content3/60'}`}/>
                    {p.isModerator && (
                        <div className="absolute -top-1 -right-1 bg-warning rounded-full p-[2px] shadow-sm">
                            <Crown className="h-2.5 w-2.5 text-white"/>
                        </div>
                    )}
                    {!p.isPresent && (
                        <div className="absolute -bottom-0.5 -right-0.5 w-3 h-3 rounded-full bg-foreground-300 border-2 border-content1"/>
                    )}
                </div>
            </motion.div>

            <Hint content={p.displayName} delay={400}>
                <motion.div className={`absolute ${isTopHalf ? 'items-end' : 'items-start'}`}
                    style={{left: '50%', top: '50%', width: `${nameLabelWidth}px`,
                        x: nameOx - nameLabelWidth / 2, y: nameOy, pointerEvents: 'auto'}}
                    initial={{opacity: 0}} animate={{opacity: 1}} transition={{delay: index * 0.04 + 0.1}}>
                    <span className={`block text-[11px] leading-tight font-medium truncate ${textAlign}
                        ${isViewer ? 'text-primary' : 'text-foreground-600'}`}>
                        {p.displayName}
                    </span>
                </motion.div>
            </Hint>
        </>
    );
}
