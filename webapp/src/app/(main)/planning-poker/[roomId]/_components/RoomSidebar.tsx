'use client';

import type {ComponentProps} from "react";
import SidebarPanel from "./SidebarPanel";

/** Tasks & history panel: inline column on desktop, slide-over drawer on mobile. */
export default function RoomSidebar({open, onClose, panel}: {
    open: boolean;
    onClose: () => void;
    panel: ComponentProps<typeof SidebarPanel>;
}) {
    return (
        <>
            <div className={`hidden sm:block border-l border-content3 bg-content2/50 backdrop-blur-sm transition-[width,min-width,border-width] duration-300 overflow-y-auto
                ${open ? 'w-72 min-w-[280px]' : 'w-0 min-w-0 border-l-0'}`}>
                {open && (
                    <div className="p-3">
                        <SidebarPanel {...panel}/>
                    </div>
                )}
            </div>

            {open && (
                <div className="sm:hidden fixed inset-0 z-50 flex">
                    <div className="flex-1 bg-black/30" onClick={onClose}/>
                    <div className="w-72 max-w-[85vw] bg-content2 border-l border-content3 overflow-y-auto">
                        <div className="p-3 pb-6">
                            <SidebarPanel {...panel}/>
                        </div>
                    </div>
                </div>
            )}
        </>
    );
}
