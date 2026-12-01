import { Type } from '@angular/core';
import { NOTIFICATIONS_ADMIN_ROUTES, notificationsAdminMenus } from '../../../projects/juice-js/notifications-admin/src/lib/notifications-admin.routes';
import { AllowlistPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/allowlist.page';
import { IntegrationPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/integration.page';
import { IntegrationsPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/integrations.page';
import { RoutesPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/routes.page';
import { render, root } from './harness';

// The tests run under Node (vitest), the console's tsconfig carries no Node types: node's modules are loaded untyped.
const node = (name: string): Promise<any> => import(/* @vite-ignore */ `node:${name}`);

/** The library's sources, found from this spec's own location (import.meta.url is the source file), whatever the working directory. */
async function sources(): Promise<{ file: string; text: string }[]> {
  const [fs, path, url] = await Promise.all([node('fs'), node('path'), node('url')]);
  const lib: string = path.join(path.dirname(url.fileURLToPath(import.meta.url)), '../../../projects/juice-js/notifications-admin/src/lib');
  const walk = (d: string): string[] => fs.readdirSync(d).flatMap((name: string) => {
    const file: string = path.join(d, name);
    return fs.statSync(file).isDirectory() ? walk(file) : file.endsWith('.ts') && !file.endsWith('.spec.ts') ? [file] : [];
  });
  return walk(lib).map(file => ({ file: path.relative(lib, file), text: fs.readFileSync(file, 'utf8') as string }));
}

// UX-2: every table header has a name (axe empty-table-header), and the user-visible name of the integrations pages is "Delivery
// channels", as the host's menu labels it (route paths, API names and the menu id stay "integrations").
describe('ux2 labels', () => {
  it('Library_EveryTableHeader_HasText', async () => {
    const files = await sources();
    expect(files.length).toBeGreaterThan(20);
    expect(files.filter(f => f.text.includes('<th')).length).toBeGreaterThan(10);
    const empty = files.flatMap(({ file, text }) => (text.match(/<th(\s[^>]*)?>\s*<\/th>/g) ?? []).map((th: string) => `${file}: ${th}`));
    expect(empty).toEqual([]);
  });

  for (const [name, page, table] of [['routes', RoutesPage, 'routes'], ['allowlist', AllowlistPage, 'allowlist']] as [string, Type<unknown>, string][]) {
    it(`${name}_EveryHeader_HasAName_TheActionColumnVisuallyHidden`, async () => {
      const f = await render(page);
      const headers = [...root(f).querySelectorAll<HTMLElement>(`[data-testid="${table}"] thead th`)];
      expect(headers.length).toBeGreaterThan(0);
      expect(headers.filter(h => !h.textContent?.trim())).toEqual([]);
      const last = headers[headers.length - 1];
      expect(last.textContent?.trim()).toBe('Actions');
      expect(last.querySelector('.jc-sr-only')?.textContent).toBe('Actions');
    });
  }

  it('Integrations_Heading_IsDeliveryChannels', async () => {
    const f = await render(IntegrationsPage);
    expect(root(f).querySelector('h1')?.textContent?.trim()).toBe('Delivery channels');
  });

  it('Integrations_RouteTitle_And_MenuLabel_AreDeliveryChannels_PathAndIdUnchanged', () => {
    const tenant = NOTIFICATIONS_ADMIN_ROUTES.find(r => r.path === 'tenants/:tenantId')!;
    const list = tenant.children!.find(r => r.path === 'integrations')!;
    expect(list.title).toBe('Delivery channels · Juice Notifications');
    const all = (menus: any[]): any[] => menus.flatMap(m => [m, ...all(m.children ?? [])]);
    const item = all(notificationsAdminMenus('/')).find(m => m.id === 'integrations');
    expect(item?.label).toBe('Delivery channels');
  });

  it('Integration_Breadcrumb_ReadsDeliveryChannels', async () => {
    const f = await render(IntegrationPage, {}, { key: 'hooks' });
    const crumb = [...root(f).querySelectorAll('a')].find(a => a.getAttribute('href')?.endsWith('/integrations'));
    expect(crumb?.textContent?.trim()).toBe('Delivery channels');
  });
});
