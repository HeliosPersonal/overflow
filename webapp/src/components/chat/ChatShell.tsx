'use client';

import {useEffect, useState, type ReactNode} from "react";
import {Drawer} from "@heroui/react";
import {Menu} from "lucide-react";
import {Button} from "@/components/ui/Button";
import {Surface} from "@/components/ui/Surface";

/** Desktop: fixed 288px sidebar column. Mobile: sidebar lives in a left HeroUI Drawer behind a menu button. */
export default function ChatShell({renderSidebar, children}: {
    /** Receives `onNavigate` so the mobile drawer closes after picking a topic. */
    renderSidebar: (onNavigate?: () => void) => ReactNode;
    children: ReactNode;
}) {
    const [open, setOpen] = useState(false);

    // The drawer is a mobile-only affordance: close it when the viewport grows to the md breakpoint.
    useEffect(() => {
        const mq = window.matchMedia("(min-width: 768px)");
        const onChange = (e: MediaQueryListEvent) => { if (e.matches) setOpen(false); };
        mq.addEventListener("change", onChange);
        return () => mq.removeEventListener("change", onChange);
    }, []);

    return (
        <div className="flex h-full min-h-0">
            <Surface as="aside" level={1} variant="flat" rounded={false} className="hidden w-72 shrink-0 p-3 md:block">
                {renderSidebar()}
            </Surface>

            <div className="flex min-h-0 min-w-0 flex-1 flex-col">
                <div className="flex items-center gap-2 p-2 md:hidden">
                    <Button isIconOnly variant="secondary" aria-label="Open chats" onPress={() => setOpen(true)}>
                        <Menu className="h-4 w-4"/>
                    </Button>
                    <span className="text-sm font-medium text-foreground-600">Chats</span>
                </div>
                {children}
            </div>

            <Drawer.Backdrop isOpen={open} onOpenChange={setOpen}>
                <Drawer.Content placement="left">
                    <Drawer.Dialog aria-label="Chats">
                        <Drawer.Body className="p-3">{renderSidebar(() => setOpen(false))}</Drawer.Body>
                    </Drawer.Dialog>
                </Drawer.Content>
            </Drawer.Backdrop>
        </div>
    );
}
