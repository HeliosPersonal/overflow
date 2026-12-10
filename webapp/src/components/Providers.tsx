'use client';

import {ReactNode} from "react";
import {useRouter} from "next/navigation";
import {ThemeProvider} from "next-themes";
import ThemeSyncer from "@/components/ThemeSyncer";
import {TimeZoneProvider} from "@/components/TimeZoneProvider";
import {Toast, RouterProvider} from '@heroui/react';

export default function Providers({children, timeZone}: {children: ReactNode; timeZone: string}) {
    const router = useRouter();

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
                    <TimeZoneProvider zone={timeZone}>{children}</TimeZoneProvider>
                </ThemeProvider>
            </div>
        </RouterProvider>
    );
}
