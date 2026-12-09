'use client';

import { usePathname } from 'next/navigation';
import { useCookieConsentStore } from '@/lib/hooks/useCookieConsentStore';
import CookiePreferencesModal from './CookiePreferencesModal';

/**
 * A small footer-style link to re-open cookie preferences.
 * Render this at the bottom of a sidebar or footer.
 */
export default function CookieSettingsButton() {
    const { openPreferences, showPreferences } = useCookieConsentStore();
    // The poker room's card picker spans the full width on phones; the floating button would overlap it.
    const inRoom = /^\/planning-poker\/(?!new(?:\/|$))[^/]+/.test(usePathname() ?? '');

    return (
        <>
            <button
                onClick={openPreferences}
                className={`${inRoom ? 'max-sm:hidden ' : ''}flex items-center justify-center
                    w-8 h-8 rounded-full bg-content2 shadow-sm text-sm
                    sm:w-auto sm:h-auto sm:rounded-lg sm:bg-transparent sm:shadow-none sm:text-xs
                    text-foreground-600 hover:text-foreground-800 transition-colors`}
                aria-label="Cookie Settings"
            >
                <span className="sm:hidden">🍪</span>
                <span className="hidden sm:inline">🍪 Cookie Settings</span>
            </button>
            {showPreferences && <CookiePreferencesModal />}
        </>
    );
}

