/**
 * Time zone helpers. A "zone" is an IANA id such as "Europe/Kyiv". The effective zone of a request is
 * `profile preference ?? browser zone ?? UTC` (see `./server.ts`); everything that shows or groups dates takes it explicitly,
 * so server and client render the same output.
 */

export const DEFAULT_ZONE = "UTC";
/** Cookie with the browser's own zone (written by TimeZoneSync). */
export const BROWSER_ZONE_COOKIE = "tz";
/** Cookie mirroring the signed-in user's saved preference (absent = automatic). */
export const PREFERRED_ZONE_COOKIE = "tz-pref";

const formatters = new Map<string, Intl.DateTimeFormat>();

function partsFormatter(zone: string): Intl.DateTimeFormat {
    let f = formatters.get(zone);
    if (!f) {
        f = new Intl.DateTimeFormat("en-US", {
            timeZone: zone, hourCycle: "h23",
            year: "numeric", month: "2-digit", day: "2-digit", hour: "2-digit", minute: "2-digit", second: "2-digit",
        });
        formatters.set(zone, f);
    }
    return f;
}

export function isValidZone(zone: string | null | undefined): zone is string {
    if (!zone || zone.length > 64) return false;
    try {
        new Intl.DateTimeFormat("en-US", {timeZone: zone});
        return true;
    } catch {
        return false;
    }
}

/** Picks the first valid zone: saved preference, then the browser's, then UTC. */
export function resolveZone(preferred?: string | null, browser?: string | null): string {
    if (isValidZone(preferred)) return preferred;
    if (isValidZone(browser)) return browser;
    return DEFAULT_ZONE;
}

export function browserZone(): string {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || DEFAULT_ZONE;
}

type Ymd = {year: number; month: number; day: number};

function zonedParts(date: Date, zone: string) {
    const get: Record<string, number> = {};
    for (const p of partsFormatter(zone).formatToParts(date)) {
        if (p.type !== "literal") get[p.type] = Number(p.value);
    }
    return {year: get.year, month: get.month, day: get.day, hour: get.hour, minute: get.minute, second: get.second};
}

/** Offset (zone minus UTC) in ms at the given instant. */
function offsetMs(date: Date, zone: string): number {
    const p = zonedParts(date, zone);
    const asUtc = Date.UTC(p.year, p.month - 1, p.day, p.hour, p.minute, p.second);
    return asUtc - Math.floor(date.getTime() / 1000) * 1000;
}

const pad = (n: number) => String(n).padStart(2, "0");

/** Calendar date ("yyyy-MM-dd") of an instant in the zone. */
export function dateInZone(date: Date, zone: string): string {
    const p = zonedParts(date, zone);
    return `${p.year}-${pad(p.month)}-${pad(p.day)}`;
}

export function todayInZone(zone: string, now: Date = new Date()): string {
    return dateInZone(now, zone);
}

function parseYmd(ymd: string): Ymd {
    const [year, month, day] = ymd.split("-").map(Number);
    return {year, month, day};
}

/** The instant at which the zone's calendar day `ymd` starts (handles DST shifts at midnight by re-checking the offset). */
export function startOfDayInZone(ymd: string, zone: string): Date {
    const {year, month, day} = parseYmd(ymd);
    const guess = Date.UTC(year, month - 1, day);
    let start = guess - offsetMs(new Date(guess), zone);
    start = guess - offsetMs(new Date(start), zone);
    return new Date(start);
}

/** `ymd` shifted by `days` calendar days. */
export function addDays(ymd: string, days: number): string {
    const {year, month, day} = parseYmd(ymd);
    return new Date(Date.UTC(year, month - 1, day + days)).toISOString().slice(0, 10);
}

/** Whole calendar days between the zone's dates of `date` and `now` (0 = same day, 1 = yesterday ...). */
export function calendarDaysAgo(date: Date, now: Date, zone: string): number {
    const a = Date.parse(`${dateInZone(date, zone)}T00:00:00Z`);
    const b = Date.parse(`${dateInZone(now, zone)}T00:00:00Z`);
    return Math.round((b - a) / 86_400_000);
}

export function formatDate(value: string | Date, zone: string): string {
    return new Intl.DateTimeFormat("en-GB", {timeZone: zone, day: "2-digit", month: "2-digit", year: "numeric"})
        .format(typeof value === "string" ? new Date(value) : value);
}

export function formatDateTime(value: string | Date, zone: string): string {
    return new Intl.DateTimeFormat("en-GB", {
        timeZone: zone, day: "2-digit", month: "2-digit", year: "numeric", hour: "2-digit", minute: "2-digit", hourCycle: "h23",
    }).format(typeof value === "string" ? new Date(value) : value);
}

/** Every zone the browser knows, UTC first. */
export function listZones(): string[] {
    const supported = (Intl as unknown as {supportedValuesOf?: (key: string) => string[]}).supportedValuesOf;
    const zones = supported ? supported("timeZone") : [];
    return [DEFAULT_ZONE, ...zones.filter(z => z !== DEFAULT_ZONE)];
}
