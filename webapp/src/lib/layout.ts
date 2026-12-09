/**
 * Right sidebar ("Popular models this week" + support button) is shown on profile pages only.
 * Chat (spec 5.1), poker rooms, admin and auth pages use the full width.
 */
export function showRightSidebar(pathname: string): boolean {
    return pathname === '/profiles' || pathname.startsWith('/profiles/');
}
