import Link from "next/link";
import {buttonVariants} from "@heroui/react";

/** Chat-scoped 404 (deleted or foreign topic): keeps the sidebar visible. */
export default function ChatNotFound() {
    return (
        <div className="flex h-full flex-col items-center justify-center gap-4 px-4 text-center">
            <h2 className="text-2xl font-semibold text-foreground-800">Chat not found</h2>
            <p className="text-foreground-600">It may have been deleted, or it belongs to another account.</p>
            <Link href="/chat" className={buttonVariants({variant: "primary"})}>Start a new chat</Link>
        </div>
    );
}
