'use client';

import {ReactNode, useEffect} from "react";
import {useRouter} from "next/navigation";
import {ThemeProvider} from "next-themes";
import {useTagStore} from "@/lib/hooks/useTagStore";
import {getTags} from "@/lib/actions/tag-actions";
import ThemeSyncer from "@/components/ThemeSyncer";
import {Toast, RouterProvider} from '@heroui/react';

export default function Providers({children}: {children: ReactNode}) {
    const router = useRouter();
    const setTags = useTagStore(state => state.setTags);
    
    useEffect(() => {
        const loadTags = async () => {
            const {data: tags} = await getTags();
            if (tags) setTags(tags);
        }
        
        void loadTags();
    }, [setTags])
    
    return (
        <RouterProvider navigate={router.push}>
            <div className="h-full flex flex-col">
                <Toast.Provider placement="bottom end" />
                <ThemeProvider
                    attribute='class'
                    defaultTheme='system'
                    enableSystem
                    storageKey='overflow-theme'
                >
                    <ThemeSyncer />
                    {children}
                </ThemeProvider>
            </div>
        </RouterProvider>
    );
}