'use client';

import {useTheme} from "next-themes";
import {Sun} from "@/components/animated-icons/Sun";
import {Moon} from "@/components/animated-icons/Moon";
import {useMounted} from "@/lib/hooks/useMounted";
import {updateThemePreference} from "@/lib/actions/profile-actions";
import {ThemePreference} from "@/lib/types";
import {Button} from '@/components/ui/Button';

export default function ThemeToggle() {
    const {theme, setTheme} = useTheme();
    const mounted = useMounted();

    if (!mounted) return null;

    function handleToggle() {
        const next = theme === 'light' ? 'dark' : 'light';
        setTheme(next);
        // Persist to profile (fire-and-forget — fails silently for logged-out users)
        const preference: ThemePreference = next === 'dark' ? 'Dark' : 'Light';
        void updateThemePreference(preference);
    }

    return (
        <Button
            variant="ghost"
            isIconOnly
            aria-label='Toggle Theme'
            onPress={handleToggle}
        >
            {theme === 'light' ? (
                <Moon size={24} />
            ) : (
                <Sun size={28} />
            )}
        </Button>
    );
}