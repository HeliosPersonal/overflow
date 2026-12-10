import type React from "react";
import {getProfileById} from "@/lib/actions/profile-actions";
import {getMyChatStats} from "@/lib/actions/stats-actions";
import {notFound} from "next/navigation";
import ProfileDetailed from "@/app/(main)/profiles/[id]/ProfileDetailed";
import ProfileChatStats from "@/app/(main)/profiles/[id]/ProfileChatStats";
import {auth} from "@/auth";
import {getEffectiveZone} from "@/lib/time/server";
import {todayInZone} from "@/lib/time/zone";

type Params = Promise<{id: string}>
export default async function Page({params}: {params: Params}) {
    const [session, {id}] = await Promise.all([auth(), params]);
    const currentUser = session?.user ?? null;
    const {data: profile, error} = await getProfileById(id);
    const currentUserProfile = currentUser?.id === id;

    if (error) {
        return (
            <div className="min-h-full px-3 sm:px-6 flex flex-col gap-3 pt-4">
                <h1>Profile details</h1>
                <p className="text-sm text-foreground-600">{error.message}</p>
            </div>
        );
    }

    if (!profile) return notFound();

    // Chats are private: /stats/me only ever returns the caller's own data, so other profiles show a note.
    let statsSlot: React.ReactNode = <p className="text-sm text-foreground-500">Chat activity is private.</p>;
    if (currentUserProfile) {
        const {data: stats, error: statsError} = await getMyChatStats();
        statsSlot = stats
            ? <ProfileChatStats stats={stats} today={todayInZone(await getEffectiveZone())}/>
            : <p className="text-sm text-foreground-500">{statsError?.message ?? "Chat statistics are unavailable right now."}</p>;
    }

    return (
        <div className="min-h-full px-3 sm:px-6 flex flex-col gap-3 pt-4 pb-6">
            <h1>Profile details</h1>
            <ProfileDetailed
                profile={profile}
                currentUserProfile={currentUserProfile}
                session={currentUserProfile ? session : null}
                statsSlot={statsSlot}
            />
        </div>
    );
}
