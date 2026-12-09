import {darkTheme, lightTheme} from "./colors";

/**
 * Generates the CSS variables for both themes from `colors.ts`.
 *
 * - HeroUI v3 variables (`--accent`, `--surface`, `--field-background`, …) so
 *   every HeroUI component picks up the Overflow palette.
 * - Numbered-scale aliases (`--primary-500`, `--foreground-400`, `--content2`,
 *   `--default-200`, …) that globals.css exposes to Tailwind as `bg-primary`,
 *   `text-foreground-400`, `bg-content2`, … (see the `@theme inline` block).
 *
 * Rendered once in the root layout as an unlayered <style>, so it overrides the
 * HeroUI defaults that live in `@layer theme`.
 */

type Theme = typeof lightTheme | typeof darkTheme;
type Scale = Record<string, string>;

const SHADES = ["50", "100", "200", "300", "400", "500", "600", "700", "800", "900"] as const;

function scaleVars(name: string, scale: Scale): string[] {
    const vars = SHADES.map(shade => `--${name}-${shade}:${scale[shade]}`);
    if (scale.DEFAULT) vars.push(`--${name}:${scale.DEFAULT}`);
    if (scale.foreground) vars.push(`--${name}-foreground:${scale.foreground}`);
    return vars;
}

function themeVars(t: Theme): string {
    const fg = t.foreground as unknown as Scale;
    const vars = [
        // ── HeroUI v3 variables ──
        `--background:${t.background}`,
        `--foreground:${fg.DEFAULT}`,
        `--surface:${t.content1.DEFAULT}`,
        `--surface-foreground:${t.content1.foreground}`,
        `--surface-secondary:${t.content2.DEFAULT}`,
        `--surface-secondary-foreground:${t.content2.foreground}`,
        `--surface-tertiary:${t.content3.DEFAULT}`,
        `--surface-tertiary-foreground:${t.content3.foreground}`,
        `--overlay:${t.content1.DEFAULT}`,
        `--overlay-foreground:${t.content1.foreground}`,
        `--muted:${fg["500"]}`,
        `--accent:${t.primary.DEFAULT}`,
        `--accent-foreground:${t.primary.foreground}`,
        `--default:${t.default.DEFAULT}`,
        `--default-foreground:${t.default.foreground}`,
        `--success:${t.success.DEFAULT}`,
        `--success-foreground:${t.success.foreground}`,
        `--warning:${t.warning.DEFAULT}`,
        `--warning-foreground:${t.warning.foreground}`,
        `--danger:${t.danger.DEFAULT}`,
        `--danger-foreground:${t.danger.foreground}`,
        `--field-background:${(t.default as unknown as Scale)["100"]}`,
        `--field-foreground:${fg.DEFAULT}`,
        `--border:${t.divider}`,
        `--separator:${t.divider}`,
        `--focus:${t.focus}`,
        // ── Numbered-scale aliases ──
        ...scaleVars("primary", t.primary as unknown as Scale),
        ...scaleVars("secondary", t.secondary as unknown as Scale),
        ...scaleVars("danger", t.danger as unknown as Scale),
        ...scaleVars("success", t.success as unknown as Scale),
        ...scaleVars("warning", t.warning as unknown as Scale),
        ...scaleVars("default", t.default as unknown as Scale),
        ...SHADES.map(shade => `--foreground-${shade}:${fg[shade]}`),
        `--content1:${t.content1.DEFAULT}`,
        `--content2:${t.content2.DEFAULT}`,
        `--content3:${t.content3.DEFAULT}`,
        `--content4:${t.content4.DEFAULT}`,
        `--content4-foreground:${t.content4.foreground}`,
        `--divider:${t.divider}`,
    ];
    return vars.join(";");
}

export const themeCss =
    `:root,.light{${themeVars(lightTheme)}}` +
    `.dark{${themeVars(darkTheme)}}`;
