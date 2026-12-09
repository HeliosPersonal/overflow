import {CheckCircle} from "lucide-react";
import {motion} from "framer-motion";

export default function FlipCard({hasVoted, isRevealed, revealedVote, sizeClass}: {
    hasVoted: boolean; isRevealed: boolean;
    revealedVote?: string | null; sizeClass?: string;
}) {
    const showFront = isRevealed;

    return (
        <div className={sizeClass ?? 'w-[54px] h-[74px]'} style={{perspective: '600px'}}>
            <motion.div className="relative w-full h-full" style={{transformStyle: 'preserve-3d'}}
                animate={{rotateY: showFront ? 0 : 180}}
                transition={{duration: 0.45, ease: [0.4, 0, 0.2, 1]}}>
                <div className={`absolute inset-0 rounded-lg border-2 flex items-center justify-center
                    ${isRevealed && revealedVote ? 'border-primary/50 bg-content1 shadow-md' : 'border-content3 bg-content1'}`}
                    style={{backfaceVisibility: 'hidden'}}>
                    <span className="text-lg font-black text-primary tabular-nums">{revealedVote ?? '—'}</span>
                </div>
                <div className={`absolute inset-0 rounded-lg border-2 flex items-center justify-center
                    ${hasVoted ? 'border-success/40 bg-content1 shadow-md' : 'border-content3 bg-content1'}`}
                    style={{backfaceVisibility: 'hidden', transform: 'rotateY(180deg)'}}>
                    {hasVoted ? <CheckCircle className="h-5 w-5 text-success"/> :
                        <span className="text-foreground-500/60 text-sm font-medium">?</span>}
                </div>
            </motion.div>
        </div>
    );
}
