/**
 * Re-export barrel — keeps existing `import { … } from '@/lib/util'` working.
 * Prefer importing from the focused module directly in new code:
 *   @/lib/toast   — errorToast, successToast, handleError
 *   @/lib/format  — fuzzyTimeAgo, timeAgo
 */
export { errorToast, successToast, handleError } from './toast';
export { fuzzyTimeAgo, timeAgo } from './format';

