import Link from "next/link";

const OPTIONS = [7, 30, 90] as const;

export default function DaysFilter({days}: { days: number }) {
    return (
        <div className="flex items-center gap-1" role="group" aria-label="Time range">
            {OPTIONS.map(option => (
                <Link
                    key={option}
                    href={`/admin/stats?days=${option}`}
                    aria-current={option === days ? "true" : undefined}
                    className={`rounded-lg px-3 py-1.5 text-sm font-medium transition-colors ${
                        option === days
                            ? "bg-primary text-primary-foreground"
                            : "text-foreground-600 hover:bg-content3"
                    }`}
                >
                    {option}d
                </Link>
            ))}
        </div>
    );
}
