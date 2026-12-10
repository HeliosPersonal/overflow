import {cookies} from "next/headers";
import {BROWSER_ZONE_COOKIE, PREFERRED_ZONE_COOKIE, resolveZone} from "@/lib/time/zone";

/** Effective zone of the current request: saved preference, else the browser's zone, else UTC. */
export async function getEffectiveZone(): Promise<string> {
    const jar = await cookies();
    return resolveZone(jar.get(PREFERRED_ZONE_COOKIE)?.value, jar.get(BROWSER_ZONE_COOKIE)?.value);
}
