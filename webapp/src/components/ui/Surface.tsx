import clsx from "clsx";
import React from "react";

export type SurfaceLevel = 1 | 2 | 3;
export type SurfaceVariant = "raised" | "sunken" | "flat";
export type SurfaceElevation = "sm" | "md" | "lg";

export interface SurfaceStyle {
    level?: SurfaceLevel;
    variant?: SurfaceVariant;
    elevation?: SurfaceElevation;
    interactive?: boolean;
    /** `true` = rounded-2xl, `false` = none, or a radius class (e.g. `rounded-lg`). */
    rounded?: boolean | string;
}

const BG: Record<SurfaceLevel, string> = {
    1: "bg-content1",
    2: "bg-content2",
    3: "bg-content3",
};

const SHADOW: Record<Exclude<SurfaceVariant, "flat">, Record<SurfaceElevation, string>> = {
    raised: {sm: "shadow-raise-sm", md: "shadow-raise-md", lg: "shadow-raise-lg"},
    sunken: {sm: "shadow-inset-sm", md: "shadow-inset-md", lg: "shadow-inset-md"},
};

/**
 * Class list for a depth-system surface (STYLE.md §1–2). Tone + shadow carry the
 * separation, so this never emits a border.
 */
export function surfaceClasses({
    level = 2,
    variant = "raised",
    elevation = "sm",
    interactive = false,
    rounded = true,
}: SurfaceStyle = {}): string {
    return clsx(
        BG[level],
        variant !== "flat" && SHADOW[variant][elevation],
        rounded === true ? "rounded-2xl" : rounded || undefined,
        interactive && variant === "raised" && "transition-shadow hover:shadow-raise-lg",
    );
}

type SurfaceTag = "div" | "section" | "article" | "aside" | "li" | "header" | "footer";

export interface SurfaceProps extends SurfaceStyle, React.HTMLAttributes<HTMLElement> {
    as?: SurfaceTag;
}

export function Surface({
    as: Tag = "div",
    level,
    variant,
    elevation,
    interactive,
    rounded,
    className,
    ...rest
}: SurfaceProps) {
    return (
        <Tag
            className={clsx(surfaceClasses({level, variant, elevation, interactive, rounded}), className)}
            {...rest}
        />
    );
}
