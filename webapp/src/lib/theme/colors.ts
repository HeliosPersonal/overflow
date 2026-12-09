/**
 * ─── Overflow Color Palette ──────────────────────────────────────────────────
 *
 * Single source of truth for every color used in the app.
 * Edit palettes here → `css.ts` turns them into the CSS variables HeroUI v3
 * reads (`--accent`, `--surface`, …) plus the numbered-scale aliases used by
 * the app (`bg-primary-100`, `text-foreground-600`, `bg-content2`, …), and any
 * JS code that needs raw hex values imports them from this file.
 *
 * Each semantic palette: 50–900 shades + DEFAULT + foreground (contrast text)
 *
 * @see https://www.heroui.com/docs/react/getting-started/theming
 * ─────────────────────────────────────────────────────────────────────────────
 */

// ── Brand (Primary) ─────────────────────────────────────────────────────────
// Purple accent used for primary actions, focus rings, and active states.
export const brand = {
  50:  "#f3eff8",
  100: "#e4daf0",
  200: "#c9b5e1",
  300: "#a98bcb",
  400: "#8a64b3", // dark-mode primary DEFAULT
  500: "#6b4899", // light-mode primary DEFAULT
  600: "#543a7a",
  700: "#3d2b5c",
  800: "#271b3d",
  900: "#130d1f",
} as const;

// ── Secondary ───────────────────────────────────────────────────────────────
export const secondary = {
  50:  "#f5f0ff",
  100: "#ece0ff",
  200: "#d4bbf7",
  300: "#b894e8",
  400: "#9573da",
  500: "#7c5fc2",
  600: "#634ca0",
  700: "#4a3978",
  800: "#322650",
  900: "#191328",
  DEFAULT: "#9573da",
  foreground: "#ffffff",
} as const;

// ── Danger ──────────────────────────────────────────────────────────────────
export const danger = {
  50:  "#fee7ef",
  100: "#fdd0df",
  200: "#faa0bf",
  300: "#f871a0",
  400: "#f54180",
  500: "#f31260",
  600: "#c20e4d",
  700: "#920b3a",
  800: "#610726",
  900: "#310413",
  DEFAULT: "#f31260",
  foreground: "#ffffff",
} as const;

// ── Success ─────────────────────────────────────────────────────────────────
export const success = {
  50:  "#e8faf0",
  100: "#d1f4e0",
  200: "#a2e9c1",
  300: "#74dfa2",
  400: "#45d483",
  500: "#17c964",
  600: "#12a150",
  700: "#0e793c",
  800: "#095028",
  900: "#052814",
  DEFAULT: "#17c964",
  foreground: "#000000",
} as const;

// ── Warning ─────────────────────────────────────────────────────────────────
export const warning = {
  50:  "#fefce8",
  100: "#fdedd3",
  200: "#fbdba7",
  300: "#f9c97c",
  400: "#f7b750",
  500: "#f5a524",
  600: "#c4841d",
  700: "#936316",
  800: "#62420e",
  900: "#312107",
  DEFAULT: "#f5a524",
  foreground: "#000000",
} as const;

// ── Zinc (neutral base for default + foreground) ────────────────────────────
// Shared palette — light and dark themes pick from opposite ends.
export const zinc = {
  50:  "#fafafa",
  100: "#f4f4f5",
  200: "#e4e4e7",
  300: "#d4d4d8",
  400: "#a1a1aa",
  500: "#71717a",
  600: "#52525b",
  700: "#3f3f46",
  800: "#27272a",
  900: "#18181b",
} as const;

// ── Theme-specific compositions ─────────────────────────────────────────────
// These combine the raw palettes above into the shapes css.ts needs.

// ── Per-theme accent DEFAULTs ───────────────────────────────────────────────
// The same hue is used both as a button fill (with `foreground` on top) and as text on cards /
// the canvas, so DEFAULT must pass AA (4.5:1) in both roles. Light theme: the -600/-700 shades
// (white foreground). Dark theme: the light shades (black foreground), like success/warning.
// Numbered scales (`bg-danger-100`, …) are unchanged. Enforced in contrast.test.ts.
const lightAccent = {
  secondary: {...secondary, DEFAULT: secondary[600], foreground: "#ffffff"},
  danger:    {...danger,    DEFAULT: danger[600],    foreground: "#ffffff"},
  success:   {...success,   DEFAULT: success[700],   foreground: "#ffffff"},
  warning:   {...warning,   DEFAULT: warning[700],   foreground: "#ffffff"},
} as const;

const darkAccent = {
  secondary: {...secondary, DEFAULT: secondary[300], foreground: "#000000"},
  danger:    {...danger,    DEFAULT: danger[300],    foreground: "#000000"},
  success,
  warning,
} as const;

export const lightTheme = {
  // Grey canvas → near-white chrome → white cards: lighter = closer (STYLE.md §1).
  background: zinc[100],
  foreground: {
    DEFAULT: "#11181C",
    ...zinc, // 50=lightest … 900=darkest
  },
  primary: {
    ...brand,
    DEFAULT: brand[500],
    foreground: "#ffffff",
  },
  secondary: lightAccent.secondary,
  danger: lightAccent.danger,
  success: lightAccent.success,
  warning: lightAccent.warning,
  default: {
    ...zinc,
    DEFAULT: zinc[300],
    foreground: "#11181C",
  },
  divider: "rgba(0,0,0,0.12)" as string,
  focus: brand[500],
  overlay: "#000000",
  // HeroUI components (Card, popovers) read --surface/--overlay; they must be white cards,
  // not the near-white chrome, or they vanish against the grey canvas.
  surface: { DEFAULT: "#ffffff", foreground: "#11181C" },
  surfaceSecondary: { DEFAULT: zinc[100], foreground: zinc[800] },
  surfaceTertiary: { DEFAULT: zinc[200], foreground: zinc[700] },
  content1: { DEFAULT: zinc[50],   foreground: "#11181C" }, // chrome: nav, sidebars
  content2: { DEFAULT: "#ffffff",  foreground: zinc[800] }, // cards
  content3: { DEFAULT: zinc[200],  foreground: zinc[700] }, // interactive / sunken
  content4: { DEFAULT: zinc[300],  foreground: zinc[600] }, // pressed
} as const;

export const darkTheme = {
  background: "#000000",
  foreground: {
    DEFAULT: "#ECEDEE",
    // Inverted: 50=darkest … 900=lightest
    50:  zinc[900],
    100: zinc[800],
    200: zinc[700],
    300: zinc[600],
    400: zinc[500],
    500: zinc[400],
    600: zinc[300],
    700: zinc[200],
    800: zinc[100],
    900: zinc[50],
  },
  primary: {
    ...brand,
    DEFAULT: brand[400],
    foreground: "#ffffff",
  },
  secondary: darkAccent.secondary,
  danger: darkAccent.danger,
  success: darkAccent.success,
  warning: darkAccent.warning,
  default: {
    // Inverted
    DEFAULT: zinc[700],
    foreground: "#ECEDEE",
    50:  zinc[900],
    100: zinc[800],
    200: zinc[700],
    300: zinc[600],
    400: zinc[500],
    500: zinc[400],
    600: zinc[300],
    700: zinc[200],
    800: zinc[100],
    900: zinc[50],
  },
  divider: "rgba(255,255,255,0.12)" as string,
  focus: brand[400],
  overlay: "#000000",
  surface: { DEFAULT: zinc[900], foreground: "#ECEDEE" },
  surfaceSecondary: { DEFAULT: zinc[800], foreground: zinc[300] },
  surfaceTertiary: { DEFAULT: zinc[700], foreground: zinc[200] },
  content1: { DEFAULT: zinc[900], foreground: "#ECEDEE" },
  content2: { DEFAULT: zinc[800], foreground: zinc[300] },
  content3: { DEFAULT: zinc[700], foreground: zinc[200] },
  content4: { DEFAULT: zinc[600], foreground: zinc[100] },
} as const;

// ── Confetti / decorative palette ───────────────────────────────────────────
// Pre-built array of brand-matched hex values for confetti, charts, etc.
export const celebrationColors = [
  secondary.DEFAULT,  // purple
  warning[500],       // gold
  warning[400],       // lighter gold
  success[500],       // green
  success[400],       // lighter green
  danger[500],        // pink-red
  danger[400],        // lighter pink
] as const;

