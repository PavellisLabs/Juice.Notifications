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

  // jsdom has no layout, so the guard is on the source: .jc-sr-only is absolutely positioned, and a label outside a positioned scroll
  // box escapes it and widens the page at 390 px (e2e/ux.mjs, e2e/forms-layout.mjs measure it).
  it('Library_HiddenHeaderLabels_StayInsideAPositionedScrollBox', async () => {
    const [fs, path, url] = await Promise.all([node('fs'), node('path'), node('url')]);
    const scss: string = fs.readFileSync(path.join(path.dirname(url.fileURLToPath(import.meta.url)),
      '../../../projects/juice-js/notifications-admin/styles/_notifications-admin.scss'), 'utf8');
    expect(scss).toMatch(/\.na-table-scroll\s*\{[^}]*position:\s*relative/);
    const files = await sources();
    // Each table's text (up to the next) whose label is in it, and the text before it, which must end with the scroll box's opening tag.
    const outside = files.flatMap(({ file, text }) => {
      const parts = text.split('<table');
      return parts.slice(1).flatMap((table, i) =>
        table.includes('jc-sr-only') && !/<div class="na-table-scroll"( naTableScroll="[^"]+")?>$/.test(parts[i].trimEnd()) ? [`${file}, table ${i + 1}`] : []);
    });
    expect(outside).toEqual([]);
    expect(files.filter(f => f.text.includes('jc-sr-only')).length).toBe(12);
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

  // UX-2 item 3: every page's title is the shared page header's h1 (jc-page-header, @juice-js/layout's); no page writes its own h1.
  // The tenant shell is the bar around a tenant's pages, not a page with a title.
  it('Library_EveryPage_TitlesWithThePageHeader_NoneKeepsABareH1', async () => {
    const files = await sources();
    const pages = files.filter(f => /^pages[\\/].*\.page\.ts$/.test(f.file) && !f.file.endsWith('tenant-shell.page.ts'));
    expect(pages.length).toBeGreaterThan(20);
    expect(pages.filter(f => (f.text.match(/<jc-page-header[\s>/]/g) ?? []).length !== 1).map(f => f.file)).toEqual([]);
    expect(pages.filter(f => !/import \{[^}]*\bPageHeader\b[^}]*\} from '@juice-js\/layout';/.test(f.text)).map(f => f.file)).toEqual([]);
    expect(files.filter(f => /<h1[\s>]/.test(f.text)).map(f => f.file)).toEqual([]);
    expect(files.filter(f => f.text.includes('class="na-head"><h1') || /class="na-head">\s*<h1/.test(f.text)).map(f => f.file)).toEqual([]);
  });

  it('Integrations_Heading_IsDeliveryChannels', async () => {
    const f = await render(IntegrationsPage);
    expect(root(f).querySelectorAll('h1').length).toBe(1);
    expect(root(f).querySelector('jc-page-header h1.jc-page-title')?.textContent?.trim()).toBe('Delivery channels');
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
    const crumb = [...root(f).querySelectorAll('jc-page-header a.jc-crumb')].find(a => a.getAttribute('href')?.endsWith('/integrations'));
    expect(crumb?.textContent?.trim()).toBe('Delivery channels');
    expect(root(f).querySelector('jc-page-header h1.jc-page-title')?.textContent?.trim()).toBe('hooks');
  });
});
