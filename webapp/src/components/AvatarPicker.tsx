'use client';

import { useCallback, useMemo, useState } from 'react';
import {
    generateAvatarUrl,
    AVATAR_FEATURES,
    type AvatarOptions,
} from '@/lib/avatar';
import AvatarImage from "@/components/AvatarImage";
import {Button} from '@/components/ui/Button';
import Dialog from '@/components/ui/Dialog';

type Props = {
    value?: string | null;
    seed: string;
    onChange: (json: string) => void;
    children: (props: { avatarSrc: string; onOpen: () => void }) => React.ReactNode;
};

const BG_COLORS = [
    // Light pastels
    'b6e3f4', 'c0aede', 'd1d4f9', 'ffd5dc', 'ffdfbf',
    'f9e8d9', 'a3d9a5', 'f5c6aa', 'e2cfc4', 'f0e6c8',
    // Dark tones
    '2e1f3b', '1f2e3b', '1e3333', '2a2a3d', '2f332b',
];

const COLOR_FEATURES = new Set(['skinColor', 'clothesColor', 'hairColor', 'facialHairColor', 'accessoriesColor']);

export default function AvatarPicker({ value, seed, onChange, children }: Props) {
    const [open, setOpen] = useState(false);

    const initial = useMemo<AvatarOptions>(() => {
        if (value) {
            try { return JSON.parse(value); } catch { /* ignore */ }
        }
        return {};
    }, [value]);

    const [features, setFeatures] = useState<Record<string, string | undefined>>(() => {
        const f: Record<string, string | undefined> = {};
        for (const [k, v] of Object.entries(initial)) {
            if (k === 'seed' || k === 'backgroundColor') continue;
            f[k] = Array.isArray(v) ? v[0] : (v as string | undefined);
        }
        return f;
    });
    const [bg, setBg] = useState<string | undefined>(() => {
        const v = initial.backgroundColor;
        return Array.isArray(v) ? v[0] : undefined;
    });

    // Use the seed persisted inside the avatar JSON (set by ensureAvatarSeed
    // during guest creation) so the picker preview matches the actual avatar.
    // Fall back to the seed prop when no persisted seed exists (new avatars).
    const effectiveSeed = useMemo(() => {
        if (value) {
            try {
                const parsed = JSON.parse(value);
                if (parsed.seed) return parsed.seed as string;
            } catch { /* ignore */ }
        }
        return seed;
    }, [value, seed]);

    const currentOptions = useMemo<AvatarOptions>(() => {
        const opts: AvatarOptions = { seed: effectiveSeed || 'default' };
        for (const [k, v] of Object.entries(features)) {
            if (v !== undefined) opts[k] = [v];
        }
        if (bg) opts.backgroundColor = [bg];
        return opts;
    }, [effectiveSeed, features, bg]);

    const previewSrc = useMemo(() => generateAvatarUrl(effectiveSeed, currentOptions), [effectiveSeed, currentOptions]);

    const displaySrc = useMemo(() => {
        if (value) {
            try { return generateAvatarUrl(effectiveSeed, JSON.parse(value)); } catch { /* fall through */ }
        }
        return generateAvatarUrl(effectiveSeed);
    }, [effectiveSeed, value]);

    const setFeature = useCallback((key: string, val: string | undefined) => {
        setFeatures(prev => ({ ...prev, [key]: val }));
    }, []);

    const handleConfirm = useCallback(() => {
        onChange(JSON.stringify(currentOptions));
        setOpen(false);
    }, [currentOptions, onChange]);

    const handleRandomize = useCallback(() => {
        const f: Record<string, string | undefined> = {};
        for (const def of AVATAR_FEATURES) {
            f[def.key] = def.values[Math.floor(Math.random() * def.values.length)];
        }
        setFeatures(f);
        setBg(BG_COLORS[Math.floor(Math.random() * BG_COLORS.length)]);
    }, []);

    const handleOpen = useCallback(() => {
        const parsed: AvatarOptions = value ? (() => { try { return JSON.parse(value); } catch { return {}; } })() : {};
        const f: Record<string, string | undefined> = {};
        for (const [k, v] of Object.entries(parsed)) {
            if (k === 'seed' || k === 'backgroundColor') continue;
            f[k] = Array.isArray(v) ? v[0] : (v as string | undefined);
        }
        setFeatures(f);
        const bgVal = parsed.backgroundColor;
        setBg(Array.isArray(bgVal) ? bgVal[0] : undefined);
        setOpen(true);
    }, [value]);

    return (
        <>
            {children({ avatarSrc: displaySrc, onOpen: handleOpen })}

            <Dialog
                isOpen={open}
                onClose={() => setOpen(false)}
                title="Choose Your Avatar"
                backdrop="blur"
                size="lg"
                className="sm:max-w-4xl bg-content2 max-h-[90vh]"
                bodyClassName="p-0"
                footer={<>
                    <Button variant="secondary" onPress={() => setOpen(false)}>Cancel</Button>
                    <Button onPress={handleConfirm}>Save Avatar</Button>
                </>}
            >
                <div>
                        {/* ── Pinned preview ── */}
                        <div className="sticky top-0 z-10 bg-content2 border-b border-content3 px-5 py-4 flex items-center gap-4">
                            <AvatarImage
                                src={previewSrc}
                                alt="Avatar preview"
                                className="h-28 w-28 rounded-full border-3 border-primary/40 shrink-0"
                            />
                            <div className="flex flex-col gap-2">
                                <p className="text-sm text-foreground-500">
                                    Customize your look below or let fate decide.
                                </p>
                                <Button variant="secondary" size="sm" className="w-fit" onPress={handleRandomize}>
                                    🎲 Randomize
                                </Button>
                            </div>
                        </div>

                        {/* ── Feature sections ── */}
                        <div className="px-5 py-4 flex flex-col gap-5">
                            {AVATAR_FEATURES.map(def => {
                                const isColor = COLOR_FEATURES.has(def.key);
                                const selected = features[def.key];

                                return (
                                    <div key={def.key}>
                                        <h3 className="text-xs font-semibold uppercase tracking-wide text-foreground-500 mb-2">
                                            {def.label}
                                        </h3>
                                        <div className="flex flex-wrap gap-2">
                                            {isColor ? (
                                                <>
                                                    {def.values.map(v => (
                                                        <button
                                                            key={v}
                                                            type="button"
                                                            onClick={() => setFeature(def.key, v)}
                                                            className={`h-9 w-9 rounded-full ring-2 transition-[box-shadow,scale] ${
                                                                selected === v
                                                                    ? 'ring-primary scale-110'
                                                                    : 'ring-transparent hover:ring-foreground-300'
                                                            }`}
                                                            style={{ backgroundColor: `#${v}` }}
                                                        />
                                                    ))}
                                                    <button
                                                        type="button"
                                                        onClick={() => setFeature(def.key, undefined)}
                                                        className={`h-9 w-9 rounded-full ring-2 transition-[box-shadow,scale] flex items-center justify-center text-xs
                                                            ${selected === undefined ? 'ring-primary scale-110' : 'ring-transparent hover:ring-foreground-300'}
                                                            bg-content3 text-foreground-600`}
                                                    >
                                                        ✕
                                                    </button>
                                                </>
                                            ) : (
                                                <>
                                                    {def.values.map(v => (
                                                        <button
                                                            key={v}
                                                            type="button"
                                                            onClick={() => setFeature(def.key, v)}
                                                            className={`rounded-xl overflow-hidden ring-2 transition-[box-shadow,scale] ${
                                                                selected === v
                                                                    ? 'ring-primary scale-110'
                                                                    : 'ring-transparent hover:ring-foreground-300'
                                                            }`}
                                                        >
                                                            <AvatarImage
                                                                src={generateAvatarUrl(effectiveSeed, { ...currentOptions, [def.key]: [v] })}
                                                                alt={v}
                                                                className="h-12 w-12"
                                                            />
                                                        </button>
                                                    ))}
                                                    <button
                                                        type="button"
                                                        onClick={() => setFeature(def.key, undefined)}
                                                        className={`h-12 w-12 rounded-xl ring-2 transition-[box-shadow,scale] flex items-center justify-center text-xs
                                                            ${selected === undefined ? 'ring-primary scale-110' : 'ring-transparent hover:ring-foreground-300'}
                                                            bg-content3 text-foreground-600`}
                                                    >
                                                        ✕
                                                    </button>
                                                </>
                                            )}
                                        </div>
                                    </div>
                                );
                            })}

                            {/* ── Background colour ── */}
                            <div>
                                <h3 className="text-xs font-semibold uppercase tracking-wide text-foreground-500 mb-2">Background</h3>
                                <div className="flex flex-wrap gap-2">
                                    {BG_COLORS.map(c => (
                                        <button
                                            key={c}
                                            type="button"
                                            onClick={() => setBg(c)}
                                            className={`h-9 w-9 rounded-full ring-2 transition-[box-shadow,scale] ${
                                                bg === c
                                                    ? 'ring-primary scale-110'
                                                    : 'ring-transparent hover:ring-foreground-300'
                                            }`}
                                            style={{ backgroundColor: `#${c}` }}
                                        />
                                    ))}
                                    <button
                                        type="button"
                                        onClick={() => setBg(undefined)}
                                        className={`h-9 w-9 rounded-full ring-2 transition-[box-shadow,scale] flex items-center justify-center text-xs
                                            ${bg === undefined
                                                ? 'ring-primary scale-110'
                                                : 'ring-transparent hover:ring-foreground-300'
                                            } bg-content3 text-foreground-600`}
                                    >
                                        ✕
                                    </button>
                                </div>
                            </div>
                        </div>
                </div>
            </Dialog>
        </>
    );
}
