'use client'

import {useEffect, useState} from "react";
import {useSearchParams, useRouter} from "next/navigation";
import {User} from "lucide-react";
import {createGuestAndSignIn} from "@/lib/auth/create-guest";
import AvatarPicker from "@/components/AvatarPicker";
import GoogleSignInButton from "@/components/auth/GoogleSignInButton";
import {AVATAR_EYES, AVATAR_MOUTH} from "@/lib/avatar";
import AvatarImage from "@/components/AvatarImage";
import {Separator} from '@heroui/react';
import {Button} from '@/components/ui/Button';
import {TextInput} from '@/components/ui/Field';
import {Surface} from "@/components/ui/Surface";
import {safeCallbackUrl} from '@/lib/safe-callback';

export default function AuthGatePage() {
    const searchParams = useSearchParams();
    const router = useRouter();
    const callbackUrl = safeCallbackUrl(searchParams.get("callbackUrl"));
    const [name, setName] = useState('');
    // Random starter face is picked after mount: a random useState initializer renders a different
    // avatar on the server and the client (hydration mismatch).
    const [avatarJson, setAvatarJson] = useState<string | null>(null);
    useEffect(() => {
        const eyes = AVATAR_EYES[Math.floor(Math.random() * AVATAR_EYES.length)];
        const mouth = AVATAR_MOUTH[Math.floor(Math.random() * AVATAR_MOUTH.length)];
        // eslint-disable-next-line react-hooks/set-state-in-effect -- mount-only client randomisation (see above)
        setAvatarJson(JSON.stringify({eyes: [eyes], mouth: [mouth]}));
    }, []);
    const [loading, setLoading] = useState(false);
    const [error, setError] = useState<string | null>(null);

    async function handleContinueAsGuest() {
        if (!name.trim()) return;
        setLoading(true);
        setError(null);

        try {
            const result = await createGuestAndSignIn(name, avatarJson ?? undefined);

            if (result.ok) {
                window.location.href = callbackUrl;
            } else {
                setError(result.error);
                setLoading(false);
            }
        } catch {
            setError('An unexpected error occurred.');
            setLoading(false);
        }
    }

    return (
        <div className='min-h-full flex items-center justify-center'>
            <div className='w-full max-w-md space-y-6 px-4 py-8'>
                <div className='text-center'>
                    <h1 className='text-4xl font-bold mb-2'>Welcome to Overflow</h1>
                    <p className='text-foreground-600'>
                        Sign in to your account or continue as a guest.
                    </p>
                </div>

                {/* Sign in card */}
                <Surface className="p-5 flex flex-col gap-3">
                    <h2 className="text-lg font-semibold text-foreground-700">Have an account?</h2>
                    <p className="text-sm text-foreground-500">
                        Sign in to chat with models, track your usage, and manage your profile.
                    </p>
                    <GoogleSignInButton callbackUrl={callbackUrl} />
                    <Button variant="secondary" className="bg-accent-soft text-accent-soft-foreground w-full"
                        onPress={() => router.push(`/login?callbackUrl=${encodeURIComponent(callbackUrl)}`)}>
                        Sign In with Email
                    </Button>
                    <Button variant="secondary" className="w-full bg-content3"
                        onPress={() => router.push(`/signup?callbackUrl=${encodeURIComponent(callbackUrl)}`)}>
                        Create Account
                    </Button>
                </Surface>

                <div className="flex items-center gap-3">
                    <Separator className="flex-1"/>
                    <span className="text-sm text-foreground-600">or</span>
                    <Separator className="flex-1"/>
                </div>

                {/* Guest card */}
                <Surface className="overflow-hidden">
                    {/* Header */}
                    <div className="px-5 pt-5 pb-3">
                        <div className="flex items-center gap-2">
                            <User className="h-5 w-5 text-foreground-500"/>
                            <h2 className="text-lg font-semibold text-foreground-700">Create your profile</h2>
                        </div>
                        <p className="text-sm text-foreground-500 mt-1">
                            Choose a name and avatar to get started instantly. You can upgrade to a full account anytime.
                        </p>
                    </div>

                    <Separator />

                    {/* Display name */}
                    <div className="px-5 py-4">
                        <label className="text-xs font-semibold uppercase tracking-wide text-foreground-500 mb-2 block">
                            Display name
                        </label>
                        <TextInput
                            placeholder="Bob"
                            value={name}
                            onValueChange={setName}
                            autoFocus
                            onKeyDown={(e) => e.key === 'Enter' && handleContinueAsGuest()}
                        />
                    </div>

                    <Separator />

                    {/* Avatar */}
                    <div className="px-5 py-4">
                        <label className="text-xs font-semibold uppercase tracking-wide text-foreground-500 mb-3 block">
                            Your avatar
                        </label>
                        <AvatarPicker seed={name.trim() || 'guest'} value={avatarJson} onChange={setAvatarJson}>
                            {({avatarSrc, onOpen}) => (
                                <div className="flex flex-col items-center gap-2">
                                    <button type="button" onClick={onOpen} className="group relative">
                                        <AvatarImage
                                            src={avatarSrc}
                                            alt="Avatar"
                                            className="h-20 w-20 rounded-full border-2 border-foreground-200 group-hover:border-primary transition-colors"
                                        />
                                        <span className="absolute inset-0 flex items-center justify-center rounded-full bg-black/40 opacity-0 group-hover:opacity-100 transition-opacity text-white text-xs font-medium">
                                            Edit
                                        </span>
                                    </button>
                                    <button type="button" onClick={onOpen}
                                        className="text-xs text-primary hover:underline">
                                        Customize avatar
                                    </button>
                                </div>
                            )}
                        </AvatarPicker>
                    </div>

                    <Separator />

                    {/* Actions */}
                    <div className="px-5 py-4 flex flex-col gap-3">
                        {error && <p className="text-sm text-danger">{error}</p>}
                        <Button
                            size="lg"
                            className="w-full font-semibold"
                            isDisabled={!name.trim()}
                            isLoading={loading}
                            onPress={handleContinueAsGuest}
                        >
                            Continue as {name.trim() || 'Guest'}
                        </Button>
                    </div>
                </Surface>
            </div>
        </div>
    );
}