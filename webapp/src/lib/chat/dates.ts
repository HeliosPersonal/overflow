const HAS_ZONE = /(Z|[+-]\d{2}:?\d{2})$/i;

/** ChatService timestamps are UTC; treat a zone-less ISO string as UTC instead of local time. */
export function parseServerDate(value: string): Date {
    return new Date(HAS_ZONE.test(value) ? value : `${value}Z`);
}
