'use client';

import {createContext, ReactNode, useContext, useEffect} from "react";
import {useRouter} from "next/navigation";
import {getMyTimeZone} from "@/lib/actions/profile-actions";
import {BROWSER_ZONE_COOKIE, browserZone, DEFAULT_ZONE, isValidZone, PREFERRED_ZONE_COOKIE} from "@/lib/time/zone";

const TimeZoneContext = createContext<string>(DEFAULT_ZONE);

/** The effective zone resolved on the server for this request (saved preference, else browser, else UTC). */
export const useTimeZone = () => useContext(TimeZoneContext);

export function TimeZoneProvider({zone, children}: {zone: string; children: ReactNode}) {
    return (
        <TimeZoneContext.Provider value={zone}>
            <TimeZoneSync/>
            {children}
        </TimeZoneContext.Provider>
    );
}

const ONE_YEAR = 31_536_000;

function readCookie(name: string): string | undefined {
    return document.cookie.split("; ").find(c => c.startsWith(`${name}=`))?.slice(name.length + 1);
}

function writeCookie(name: string, value: string | null) {
    document.cookie = value === null
        ? `${name}=; path=/; max-age=0; samesite=lax`
        : `${name}=${encodeURIComponent(value)}; path=/; max-age=${ONE_YEAR}; samesite=lax`;
}

/**
 * Keeps two cookies current so server components and server actions know the zone: the browser's own zone, and the signed-in
 * user's saved preference (which follows them across devices). Refreshes the page once if either changed.
 */
function TimeZoneSync() {
    const router = useRouter();

    useEffect(() => {
        let changed = false;
        const browser = browserZone();
        if (decodeURIComponent(readCookie(BROWSER_ZONE_COOKIE) ?? "") !== browser) {
            writeCookie(BROWSER_ZONE_COOKIE, browser);
            changed = true;
        }

        void getMyTimeZone().then(saved => {
            if (saved !== undefined) {
                const current = readCookie(PREFERRED_ZONE_COOKIE);
                const wanted = isValidZone(saved) ? saved : null;
                if ((current === undefined ? null : decodeURIComponent(current)) !== wanted) {
                    writeCookie(PREFERRED_ZONE_COOKIE, wanted);
                    changed = true;
                }
            }
            if (changed) router.refresh();
        });
    }, [router]);

    return null;
}
