import type {z} from "zod";
import type {FetchResponse} from "@/lib/types";

/** Validates a backend response against a zod schema; shape drift becomes a 502-style error instead of a crash. */
export function parseStatsResponse<S extends z.ZodType>(
    res: FetchResponse<unknown>,
    schema: S,
): FetchResponse<z.infer<S>> {
    if (res.error) return {data: null, error: res.error};

    const parsed = schema.safeParse(res.data);
    if (!parsed.success) {
        return {data: null, error: {message: "Unexpected statistics response", status: 502}};
    }
    return {data: parsed.data};
}
