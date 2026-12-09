import { Avatar, Style } from '@dicebear/core';
import avataaarsDefinition from '@dicebear/styles/avataaars.json';

// DiceBear 11 ships style definitions as JSON (@dicebear/styles) and renders them with
// `new Avatar(new Style(def), options)`. The Style is parsed once and reused.
const avataaarsStyle = new Style(avataaarsDefinition);

/* ── Feature definitions ───────────────────────────────────────────── */

export type FeatureDef = { key: string; label: string; values: readonly string[] };

export const AVATAR_FEATURES: FeatureDef[] = [
    { key: 'eyes',           label: 'Eyes',         values: ['closed', 'cry', 'default', 'eyeRoll', 'happy', 'hearts', 'side', 'squint', 'surprised', 'winkWacky', 'wink', 'xDizzy'] },
    { key: 'eyebrows',       label: 'Eyebrows',     values: ['angryNatural', 'defaultNatural', 'flatNatural', 'frownNatural', 'raisedExcitedNatural', 'sadConcernedNatural', 'unibrowNatural', 'upDownNatural', 'angry', 'default', 'raisedExcited', 'sadConcerned', 'upDown'] },
    { key: 'mouth',          label: 'Mouth',        values: ['concerned', 'default', 'disbelief', 'eating', 'grimace', 'sad', 'screamOpen', 'serious', 'smile', 'tongue', 'twinkle', 'vomit'] },
    { key: 'top',            label: 'Hair / Hat',   values: ['bob', 'bun', 'curly', 'curvy', 'dreads', 'dreads01', 'dreads02', 'frida', 'fro', 'froBand', 'frizzle', 'longButNotTooLong', 'miaWallace', 'shaggy', 'shaggyMullet', 'shavedSides', 'shortCurly', 'shortFlat', 'shortRound', 'shortWaved', 'sides', 'straight01', 'straight02', 'straightAndStrand', 'theCaesar', 'theCaesarAndSidePart', 'bigHair', 'hat', 'hijab', 'turban', 'winterHat1', 'winterHat02', 'winterHat03', 'winterHat04'] },
    { key: 'hairColor',      label: 'Hair Color',   values: ['a55728', '2c1b18', 'b58143', 'd6b370', '724133', '4a312c', 'f59797', 'ecdcbf', 'c93305', 'e8e1e1'] },
    { key: 'accessories',    label: 'Accessories',  values: ['kurt', 'prescription01', 'prescription02', 'round', 'sunglasses', 'wayfarers', 'eyepatch'] },
    { key: 'accessoriesColor', label: 'Accessories Color', values: ['262e33', '65c9ff', '5199e4', '25557c', 'e6e6e6', '929598', '3c4f5c', 'b1e2ff', 'a7ffc4', 'ffafb9', 'ffffb1', 'ff488e', 'ff5c5c', 'ffffff'] },
    { key: 'clothing',       label: 'Clothing',     values: ['blazerAndShirt', 'blazerAndSweater', 'collarAndSweater', 'graphicShirt', 'hoodie', 'overall', 'shirtCrewNeck', 'shirtScoopNeck', 'shirtVNeck'] },
    { key: 'clothesColor',   label: 'Clothes Color', values: ['262e33', '65c9ff', '5199e4', '25557c', 'e6e6e6', '929598', '3c4f5c', 'b1e2ff', 'a7ffc4', 'ffafb9', 'ffffb1', 'ff488e', 'ff5c5c', 'ffffff'] },
    { key: 'facialHair',     label: 'Facial Hair',  values: ['beardLight', 'beardMajestic', 'beardMedium', 'moustacheFancy', 'moustacheMagnum'] },
    { key: 'facialHairColor', label: 'Facial Hair Color', values: ['a55728', '2c1b18', 'b58143', 'd6b370', '724133', '4a312c', 'f59797', 'ecdcbf', 'c93305', 'e8e1e1'] },
    { key: 'skinColor',      label: 'Skin',         values: ['614335', 'd08b5b', 'ae5d29', 'edb98a', 'ffdbb4', 'fd9841', 'f8d25c'] },
];

// Re-export for backwards compatibility (used by guest creation default avatar)
export const AVATAR_EYES = AVATAR_FEATURES[0].values;
export const AVATAR_MOUTH = AVATAR_FEATURES[2].values;

/* ── Options type ──────────────────────────────────────────────────── */

export type AvatarOptions = {
    seed?: string;
    [key: string]: string | string[] | undefined;
};

/* ── Generation ────────────────────────────────────────────────────── */

// Persisted avatar options (profiles store them as JSON) use the DiceBear 9 key names.
// DiceBear 11 renamed them (`<name>Variant`, `<colorGroup>Color`, `clothing` -> `clothes`,
// colors are `#`-prefixed), so translate at generation time and keep stored data valid.
const VARIANT_KEY: Record<string, string> = {
    eyes: 'eyesVariant',
    eyebrows: 'eyebrowsVariant',
    mouth: 'mouthVariant',
    top: 'topVariant',
    accessories: 'accessoriesVariant',
    clothing: 'clothesVariant',
    facialHair: 'facialHairVariant',
};

const COLOR_KEY: Record<string, string> = {
    hairColor: 'hairColor',
    accessoriesColor: 'accessoriesColor',
    clothesColor: 'clothesColor',
    facialHairColor: 'facialHairColor',
    skinColor: 'skinColor',
};

const toList = (v: string | string[]) => (Array.isArray(v) ? v : [v]);
const toHex = (c: string) => (c.startsWith('#') ? c : `#${c}`);

export function generateAvatarUrl(seed: string, options?: AvatarOptions): string {
    const opts: Record<string, unknown> = {
        seed: options?.seed ?? seed,
        borderRadius: 50,
    };

    if (options) {
        for (const [k, v] of Object.entries(options)) {
            if (v === undefined) continue;
            if (VARIANT_KEY[k]) opts[VARIANT_KEY[k]] = toList(v);
            else if (COLOR_KEY[k]) opts[COLOR_KEY[k]] = toList(v).map(toHex);
        }
    }

    // When the user explicitly selects accessories or facial hair, force probability to
    // 100% so the selection always renders (DiceBear defaults both to 10%).
    if (opts.accessoriesVariant) opts.accessoriesProbability = 100;
    if (opts.facialHairVariant) opts.facialHairProbability = 100;

    try {
        return new Avatar(avataaarsStyle, opts).toDataUri();
    } catch {
        // Stored options that no longer validate against the style: fall back to the seed-only avatar.
        return new Avatar(avataaarsStyle, { seed: String(opts.seed), borderRadius: 50 }).toDataUri();
    }
}

/* ── Parsing ───────────────────────────────────────────────────────── */

export function parseAvatarOptions(json: string | null | undefined): AvatarOptions | undefined {
    if (!json) return undefined;
    try {
        return JSON.parse(json) as AvatarOptions;
    } catch {
        return undefined;
    }
}
