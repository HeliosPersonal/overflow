import {z} from "zod";

export const updateSchema = z.object({
    displayName: z.string().trim().min(1, 'Required').max(200),
    description: z.string().max(1000).optional(),
});

export type UpdateSchema = z.infer<typeof updateSchema>;
