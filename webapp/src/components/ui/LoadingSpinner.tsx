import {Spinner} from '@heroui/react';

/** HeroUI v3 Spinner with the optional text label v2 had built in. */
export default function LoadingSpinner({label, size = 'md'}: {label?: string; size?: 'sm' | 'md' | 'lg' | 'xl'}) {
    return (
        <div role="status" className="flex flex-col items-center gap-2">
            <Spinner size={size} color="accent" aria-label={label ?? 'Loading'}/>
            {label && <span className="text-sm text-foreground-500">{label}</span>}
        </div>
    );
}
