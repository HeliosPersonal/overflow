'use client';

import {usePathname} from "next/navigation";
import PopularModels from "@/components/PopularModels";
import SupportMeButton from "@/components/SupportMeButton";
import {showRightSidebar} from "@/lib/layout";

/** Right sidebar. Visibility rule: see `showRightSidebar` in `@/lib/layout`. */
export default function RightSidebar() {
    const pathname = usePathname();

    if (!showRightSidebar(pathname)) return null;

    return (
        <aside className='basis-1/5 shrink-0 max-w-[280px] px-4 pt-4 bg-content1 overflow-y-auto'>
            <div className='flex flex-col gap-5'>
                <PopularModels/>
                <SupportMeButton variant="prominent" />
            </div>
        </aside>
    );
}
