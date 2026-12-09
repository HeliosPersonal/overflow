import { useSyncExternalStore } from 'react';

const subscribe = () => () => {};

/** True on the client after hydration, false during SSR/hydration. Avoids setState-in-effect. */
export function useMounted(): boolean {
    return useSyncExternalStore(subscribe, () => true, () => false);
}
