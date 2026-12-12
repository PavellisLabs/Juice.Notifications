import { describe, expect, it } from 'vitest';
import { NOTIFICATIONS_ADMIN_ICONS, notificationsAdminMenus } from '@juice-js/notifications-admin';

type Entry = { icon?: string; children?: Entry[] };
const icons = (entries: readonly Entry[]): string[] => entries.flatMap(e => [...(e.icon ? [e.icon] : []), ...icons(e.children ?? [])]);

// UX #111 M1: a name the icon set doesn't have draws the dashed-circle placeholder. Every entry, groups and children included, has its own.
describe('the menu icons', () => {
  it('every menu entry names an icon that provideNotificationsAdmin registers', () => {
    const named = icons(notificationsAdminMenus('/notifications') as Entry[]);
    expect(named.length).toBe(20);
    expect(named.filter(n => !(n in NOTIFICATIONS_ADMIN_ICONS))).toEqual([]);
  });
});
