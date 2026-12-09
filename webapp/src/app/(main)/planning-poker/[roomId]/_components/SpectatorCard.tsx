import {Crown, Eye} from "lucide-react";
import DiceBearAvatar from "@/components/DiceBearAvatar";
import type {PlanningPokerParticipant} from "@/lib/types";
import {type SceneDimensions, SPECTATOR_CARD_W} from "./room-constants";

export default function SpectatorCard({spectators, scene}: {
    spectators: PlanningPokerParticipant[]; scene: SceneDimensions;
}) {
    const orbitLeftFromCenter = scene.orbitRx + scene.avatarSize / 2 + scene.nameLabelWidth * 0.5 + 16 * scene.scale;
    const cardW = SPECTATOR_CARD_W * scene.scale;
    const rawLeft = `calc(50% - ${orbitLeftFromCenter + cardW}px)`;

    return (
        <>
            <div className="absolute z-10 flex-col max-h-[60%] hidden sm:flex
                    rounded-xl bg-content2/80 backdrop-blur-sm border border-content3/60 shadow-sm overflow-hidden"
                style={{width: `${cardW}px`, top: '50%', left: `max(8px, ${rawLeft})`, transform: 'translateY(-50%)'}}>
                <div className="flex items-center gap-2 px-3 py-2 border-b border-content3/40 shrink-0">
                    <Eye className="h-3.5 w-3.5 text-foreground-400 shrink-0"/>
                    <span className="text-[11px] font-semibold text-foreground-400 uppercase tracking-wide">Spectators</span>
                    <span className="text-[11px] font-bold text-foreground-500 ml-auto tabular-nums">{spectators.length}</span>
                </div>
                <div className="overflow-y-auto py-1.5 px-1.5 flex flex-col gap-0.5">
                    {spectators.map(p => (
                        <div key={p.participantId}
                             className="flex items-center gap-2 px-1.5 py-1 rounded-lg hover:bg-content3/40 transition-colors">
                            <div className="relative shrink-0">
                                <DiceBearAvatar userId={p.participantId} avatarJson={p.avatarUrl}
                                    name={p.displayName} className="h-6 w-6 opacity-70" size="sm"
                                    borderClass="border border-content3"/>
                                {p.isModerator && (
                                    <div className="absolute -top-0.5 -right-0.5 bg-warning rounded-full p-[1px]">
                                        <Crown className="h-2 w-2 text-white"/>
                                    </div>
                                )}
                            </div>
                            <span className="text-[11px] text-foreground-500 truncate leading-tight">{p.displayName}</span>
                        </div>
                    ))}
                </div>
            </div>

            <div className="absolute z-10 bottom-1 left-2 right-2 sm:hidden
                flex items-center gap-2 px-2.5 py-1.5
                rounded-lg bg-content2/80 backdrop-blur-sm border border-content3/60 shadow-sm">
                <Eye className="h-3 w-3 text-foreground-400 shrink-0"/>
                <span className="text-[10px] font-semibold text-foreground-400 uppercase shrink-0">Spectators</span>
                <div className="flex items-center -space-x-1.5 overflow-hidden flex-1 min-w-0">
                    {spectators.slice(0, 6).map(p => (
                        <DiceBearAvatar key={p.participantId} userId={p.participantId} avatarJson={p.avatarUrl}
                            name={p.displayName} className="h-5 w-5 shrink-0 opacity-70" size="sm"
                            borderClass="border border-content2"/>
                    ))}
                    {spectators.length > 6 && (
                        <span className="text-[10px] text-foreground-400 pl-1.5 shrink-0">+{spectators.length - 6}</span>
                    )}
                </div>
            </div>
        </>
    );
}
