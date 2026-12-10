"use client";

import { Profile } from "@/lib/types";
import type React from "react";
import { useState, useTransition } from "react";
import EditProfileForm from "@/app/(main)/profiles/[id]/EditProfileForm";
import { Session } from "next-auth";
import UpgradeAccountForm from "@/app/(main)/profiles/[id]/UpgradeAccountForm";
import DiceBearAvatar from "@/components/DiceBearAvatar";
import AvatarPicker from "@/components/AvatarPicker";
import { editProfile } from "@/lib/actions/profile-actions";
import { handleError, successToast } from "@/lib/util";
import { useRouter } from "next/navigation";
import AvatarImage from "@/components/AvatarImage";
import {Separator} from '@heroui/react';
import {Button} from '@/components/ui/Button';
import Snippet from '@/components/ui/Snippet';
import {Surface} from "@/components/ui/Surface";
import TimeZoneSettings from "@/app/(main)/profiles/[id]/TimeZoneSettings";

type Props = {
  profile: Profile;
  currentUserProfile: boolean;
  session?: Session | null;
  /** Server-rendered chat statistics (own profile) or a privacy note (other users). */
  statsSlot?: React.ReactNode;
};

export default function ProfileDetailed({
  profile,
  currentUserProfile,
  session,
  statsSlot,
}: Props) {
  const [editMode, setEditMode] = useState(false);
  const [avatarSaving, startAvatarSave] = useTransition();
  const router = useRouter();
  const isAnonymous = session?.user?.isAnonymous;

  function handleAvatarChange(json: string) {
    startAvatarSave(async () => {
      const { error } = await editProfile(profile.userId, {
        displayName: profile.displayName,
        description: profile.description ?? "",
        avatarUrl: json,
      });
      if (error) {
        handleError(error);
        return;
      }
      successToast("Avatar updated!");
      // editProfile calls revalidatePath('/', 'layout') which busts the Next.js cache.
      // router.refresh() re-renders TopNav which fetches fresh data from ProfileService.
      router.refresh();
    });
  }

  return (
    <div className="flex flex-col gap-4 pt-4">
      {/* Upgrade banner for anonymous users */}
      {currentUserProfile && isAnonymous && (
        <UpgradeAccountForm />
      )}

      {/* Profile card */}
      <Surface>
        <div className="flex flex-col sm:flex-row sm:justify-between sm:items-center gap-3 px-4 sm:px-5 pt-4 sm:pt-5 pb-3 sm:pb-4">
          <div className="flex items-center gap-3">
            {currentUserProfile ? (
              <AvatarPicker
                seed={profile.userId}
                value={profile.avatarUrl}
                onChange={handleAvatarChange}
              >
                {({ avatarSrc, onOpen }) => (
                  <button
                    type="button"
                    onClick={onOpen}
                    disabled={avatarSaving}
                    className="group relative shrink-0"
                  >
                    <AvatarImage
                      src={avatarSrc}
                      alt="Avatar"
                      className="h-16 w-16 rounded-full border-2 border-primary/40 group-hover:border-primary transition-colors"
                    />
                    <span className="absolute inset-0 flex items-center justify-center rounded-full bg-black/40 opacity-0 group-hover:opacity-100 transition-opacity text-white text-xs font-medium">
                      {avatarSaving ? "…" : "Edit"}
                    </span>
                  </button>
                )}
              </AvatarPicker>
            ) : (
              <DiceBearAvatar
                className="h-16 w-16"
                borderClass="border-2 border-primary"
                userId={profile.userId}
                avatarJson={profile.avatarUrl}
                name={profile.displayName?.charAt(0)}
              />
            )}
            <span className="text-xl sm:text-2xl font-bold break-words">{profile.displayName}</span>
          </div>
          {currentUserProfile && (
            <Button variant="outline" onPress={() => setEditMode((prev) => !prev)} size="sm" className="shrink-0 self-start sm:self-auto">
              {editMode ? "Cancel" : "Edit profile"}
            </Button>
          )}
        </div>
        <Separator />
        <div className="px-4 sm:px-5 py-4 sm:py-5">
          {editMode ? (
            <EditProfileForm profile={profile} setEditMode={setEditMode} />
          ) : (
            <p className="text-base sm:text-lg text-foreground-500">
              {profile?.description || "No profile description added yet"}
            </p>
          )}
        </div>
        <Separator />
        <div className="px-4 sm:px-5 py-4 sm:py-5">{statsSlot}</div>
        {currentUserProfile && (
          <>
            <Separator />
            <div className="px-4 sm:px-5 py-4 sm:py-5">
              <TimeZoneSettings saved={profile.timeZone} />
            </div>
          </>
        )}
      </Surface>

      {/* Session debug card: dev only (the JSON contains the access token) */}
      {process.env.NODE_ENV !== "production" && currentUserProfile && session && (
        <Surface>
          <div className="px-5 pt-5 pb-4 text-xl font-semibold">Session</div>
          <Separator />
          <div className="px-5 py-4">
            <Snippet>{JSON.stringify(session, null, 2)}</Snippet>
          </div>
        </Surface>
      )}
    </div>
  );
}