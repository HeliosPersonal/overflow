# User time zone

Date: 2026-12-10

## Problem

Statistics bucket events by **UTC** day, and the webapp mixes UTC (`toISOString`) with browser-local (`date-fns`) dates.
At 00:24 on 10.12 in Kyiv the profile heatmap still showed 09.12. The system needs one notion of "the user's day".

## Decisions

- **Per-user setting** `UserProfile.TimeZone` (IANA id, nullable). `null` = auto = the browser's zone.
- Effective zone in the webapp: `profile.timeZone ?? cookie "tz" (browser) ?? "UTC"`. A tiny client component keeps the cookie in sync with
  `Intl.DateTimeFormat().resolvedOptions().timeZone`, so server components and server actions know the browser zone.
- **Statistics are bucketed in 15-minute UTC slots** (96/day) instead of UTC days. 15 minutes covers every real zone offset (:30, :45).
  Documents keep their `Date` (UTC date) and gain `Slot` (0..95). Ids include the slot.
- All `/stats/*` endpoints accept `?tz=<IANA>` (invalid -> 400, missing -> UTC). Queries fetch the UTC dates covering the local
  window (+/- 1 day), convert each slot to a local date and group/filter there. "Today", the N-day window, DAU and the heatmap are all
  computed in the viewer's zone. The public aggregate cache key includes the zone.
- Existing day-granularity documents cannot be re-bucketed, so on startup a one-time migration (guarded by the write gate and a marker
  document) rebuilds the projection from the Marten event stream.
- Webapp: `lib/time` owns zone resolution and formatting (`todayInZone`, `formatDate`, `formatDateTime`, `startOfDayInZone`);
  every date display/grouping goes through it. Control: a "Time zone" select (Auto + IANA list) on the profile page of the signed-in user,
  saved with `PUT /profiles/timezone`.

## Out of scope

Per-message timestamps stay UTC in storage; display only is converted. Planning-poker server logic is unchanged.
