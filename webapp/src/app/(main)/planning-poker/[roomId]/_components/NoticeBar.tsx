import {Archive, Eye} from "lucide-react";
import {ICON_SM} from "./room-constants";

export default function NoticeBar({isSpectator, isArchived}: { isSpectator: boolean; isArchived: boolean }) {
    if (isSpectator && !isArchived) {
        return (
            <div className="absolute bottom-1 left-0 right-0 flex items-center justify-center gap-2 text-foreground-400 text-xs">
                <Eye className={ICON_SM}/><span>You are spectating. Switch to Participant to vote.</span>
            </div>
        );
    }
    if (isArchived) {
        return (
            <div className="absolute bottom-1 left-0 right-0 flex items-center justify-center gap-2 text-warning text-xs">
                <Archive className={ICON_SM}/>
                <span className="font-medium">This room has been archived and is read-only. It will be automatically deleted after the retention period.</span>
            </div>
        );
    }
    return null;
}
