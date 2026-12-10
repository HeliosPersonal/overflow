'use client';

import {useMemo, useTransition} from "react";
import {useRouter} from "next/navigation";
import {SelectField, type SelectOption} from "@/components/ui/SelectField";
import {updateTimeZone} from "@/lib/actions/profile-actions";
import {useTimeZone} from "@/components/TimeZoneProvider";
import {browserZone, listZones} from "@/lib/time/zone";
import {handleError, successToast} from "@/lib/util";

const AUTO = "__auto__";

/** Account setting: the zone that decides what "today" is in statistics and how dates are shown. */
export default function TimeZoneSettings({saved}: {saved: string | null | undefined}) {
    const router = useRouter();
    const effective = useTimeZone();
    const [pending, startTransition] = useTransition();

    const options = useMemo<SelectOption[]>(() => [
        {id: AUTO, label: `Automatic (browser: ${browserZone()})`},
        ...listZones().map(z => ({id: z, label: z.replaceAll("_", " ")})),
    ], []);

    const onChange = (value: string) => {
        startTransition(async () => {
            const {error} = await updateTimeZone(value === AUTO ? null : value);
            if (error) {
                handleError(error);
                return;
            }
            successToast("Time zone updated");
            router.refresh();
        });
    };

    return (
        <div className="flex flex-col gap-2">
            <h2 className="text-lg font-semibold text-foreground-800">Time zone</h2>
            <p className="text-sm text-foreground-500">
                Decides where a day starts in your statistics and how dates and times are shown. Currently using {effective.replaceAll("_", " ")}.
            </p>
            <div className={pending ? "max-w-sm opacity-60" : "max-w-sm"}>
                <SelectField
                    aria-label="Time zone"
                    options={options}
                    value={saved ?? AUTO}
                    onChange={onChange}
                />
            </div>
        </div>
    );
}
