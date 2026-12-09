'use client';

import {
    ClipboardCopy, LogOut, Eye, EyeOff, Archive, Pencil, Menu, MoreVertical,
} from "lucide-react";
import type {PlanningPokerRoom} from "@/lib/types";
import {ICON_SM, TITLE_MAX_LENGTH} from "./room-constants";
import {Chip, Dropdown, Label} from '@heroui/react';
import {Button} from '@/components/ui/Button';
import Hint from '@/components/ui/Hint';

const STATUS_COLOR_MAP: Record<string, 'success' | 'accent' | 'warning'> = {
    Voting: 'success', Revealed: 'accent', Archived: 'warning',
};

function StatusBadge({status}: { status: string }) {
    return <Chip size="sm" color={STATUS_COLOR_MAP[status] ?? 'default'} variant="tertiary" className="shrink-0">{status}</Chip>;
}

export default function RoomHeader({room, editingTitle, titleDraft, onTitleDraftChange, onStartEditingTitle, onRename, onCancelEditTitle, isModerator, isSpectator, isArchived, wsStatus, actionLoading, sidebarOpen, onCopyLink, onModeToggle, onArchive, onLeave, onToggleSidebar}: {
    room: PlanningPokerRoom;
    editingTitle: boolean;
    titleDraft: string;
    onTitleDraftChange: (v: string) => void;
    onStartEditingTitle: () => void;
    onRename: () => void;
    onCancelEditTitle: () => void;
    isModerator: boolean;
    isSpectator: boolean;
    isArchived: boolean;
    wsStatus: string;
    actionLoading: string | null;
    sidebarOpen: boolean;
    onCopyLink: () => void;
    onModeToggle: () => void;
    onArchive: () => void;
    onLeave: () => void;
    onToggleSidebar: () => void;
}) {
    const canEditTitle = isModerator && !isArchived;

    return (
        <div className="border-b border-content3 bg-content2/80 backdrop-blur-md z-10 shrink-0">
            <div className="max-w-[1600px] mx-auto px-2 sm:px-3 h-12 flex items-center gap-1 sm:gap-2">
                {/* Left: title + status */}
                <div className="flex items-center justify-center gap-1.5 sm:gap-2 min-w-0 flex-1">
                    {editingTitle ? (
                        <input
                            className="text-base sm:text-lg font-bold bg-content1 border border-primary rounded-md px-2 py-0.5 min-w-0 w-full sm:w-96 text-center
                            focus:outline-none focus:ring-2 focus:ring-primary/40"
                            value={titleDraft}
                            onChange={e => onTitleDraftChange(e.target.value)}
                            onKeyDown={e => {
                                if (e.key === 'Enter') onRename();
                                if (e.key === 'Escape') onCancelEditTitle();
                            }}
                            onBlur={onRename}
                            maxLength={TITLE_MAX_LENGTH}
                            autoFocus
                        />
                    ) : (
                        <div
                            className={`flex items-center gap-1 sm:gap-1.5 min-w-0 max-w-full sm:max-w-[50%] ${canEditTitle ? 'group cursor-pointer' : ''}`}
                            onClick={canEditTitle ? onStartEditingTitle : undefined}>
                            <h1 className="text-sm sm:text-lg font-bold truncate text-center">{room.title}</h1>
                            {canEditTitle && (
                                <Pencil className={`${ICON_SM} text-foreground-500 opacity-0 group-hover:opacity-100 transition-opacity shrink-0`}/>
                            )}
                        </div>
                    )}
                    <StatusBadge status={room.status}/>
                    {wsStatus !== 'connected' && (
                        <Chip size="sm" color="warning" variant="soft" className="shrink-0 hidden sm:inline-flex">
                            {wsStatus === 'connecting' ? 'Reconnecting…' : 'Offline'}
                        </Chip>
                    )}
                </div>

                {/* Right: actions */}
                <div className="flex items-center gap-1 sm:gap-1.5 shrink-0">
                    <Hint content="Copy room link">
                        <Button variant="secondary" size="sm" isIconOnly onPress={onCopyLink}>
                            <ClipboardCopy className={ICON_SM}/>
                        </Button>
                    </Hint>
                    {!isArchived && (
                        <span className="hidden sm:inline-flex">
                            <Hint content={isSpectator ? 'Switch to Participant' : 'Switch to Spectator'}>
                                <Button variant="secondary" size="sm" isIconOnly
                                        onPress={onModeToggle} isLoading={actionLoading === 'Mode'}>
                                    {isSpectator ? <EyeOff className={ICON_SM}/> : <Eye className={ICON_SM}/>}
                                </Button>
                            </Hint>
                        </span>
                    )}
                    {canEditTitle && (
                        <span className="hidden sm:inline-flex">
                            <Hint content="Archive room">
                                <Button variant="danger-soft" size="sm" isIconOnly
                                        onPress={onArchive} isLoading={actionLoading === 'Archive'}>
                                    <Archive className={ICON_SM}/>
                                </Button>
                            </Hint>
                        </span>
                    )}
                    <Hint content="Leave room">
                        <Button variant="danger-soft" size="sm" isIconOnly onPress={onLeave}>
                            <LogOut className={ICON_SM}/>
                        </Button>
                    </Hint>
                    <div className="w-px h-6 bg-content3 mx-0.5 hidden sm:block"/>
                    <Hint content="Tasks & History">
                        <Button size="sm" variant={sidebarOpen ? 'primary' : 'secondary'} isIconOnly onPress={onToggleSidebar}>
                            <Menu className={ICON_SM}/>
                        </Button>
                    </Hint>
                    <span className="sm:hidden">
                        <Dropdown>
                            <Button variant="secondary" size="sm" isIconOnly aria-label="More actions">
                                <MoreVertical className={ICON_SM}/>
                            </Button>
                            <Dropdown.Popover placement="bottom end">
                                <Dropdown.Menu aria-label="More actions"
                                    onAction={key => key === 'mode' ? onModeToggle() : onArchive()}>
                                    {!isArchived ? (
                                        <Dropdown.Item id="mode"
                                            textValue={isSpectator ? 'Switch to Participant' : 'Switch to Spectator'}>
                                            {isSpectator ? <EyeOff className={ICON_SM}/> : <Eye className={ICON_SM}/>}
                                            <Label>{isSpectator ? 'Switch to Participant' : 'Switch to Spectator'}</Label>
                                        </Dropdown.Item>
                                    ) : null}
                                    {canEditTitle ? (
                                        <Dropdown.Item id="archive" textValue="Archive room" variant="danger">
                                            <Archive className={ICON_SM}/>
                                            <Label>Archive room</Label>
                                        </Dropdown.Item>
                                    ) : null}
                                </Dropdown.Menu>
                            </Dropdown.Popover>
                        </Dropdown>
                    </span>
                </div>
            </div>
        </div>
    );
}

