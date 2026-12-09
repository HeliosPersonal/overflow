import {z} from "zod";

export const MODEL_ID_PATTERN = /^[A-Za-z0-9][A-Za-z0-9._:/-]{0,99}$/;
export const MIN_CONTEXT_WINDOW = 512;
export const MAX_CONTEXT_WINDOW = 2_000_000;

/** Mirrors the server rules (`ModelRules`); the server stays the authority. */
export const modelFormSchema = z.object({
    id: z.string().trim().regex(MODEL_ID_PATTERN, "Use letters, digits and . _ : / - (max 100 characters, starting with a letter or digit)"),
    displayName: z.string().trim().min(1, "Enter a name").max(100, "Name is too long (max 100)"),
    contextWindow: z.number({error: "Enter a number"}).int("Must be a whole number")
        .min(MIN_CONTEXT_WINDOW, `At least ${MIN_CONTEXT_WINDOW}`)
        .max(MAX_CONTEXT_WINDOW, `At most ${MAX_CONTEXT_WINDOW}`),
    supportsTools: z.boolean(),
    enabled: z.boolean(),
    visibility: z.enum(["all", "adminsOnly"]),
});
export type ModelFormInput = z.infer<typeof modelFormSchema>;
