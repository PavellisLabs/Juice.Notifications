import { Type } from '@angular/core';
import { AllowlistPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/allowlist.page';
import { IntegrationsPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/integrations.page';
import { RoutesPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/routes.page';
import { render, root } from './harness';

// UX-2: every table header has a name (axe empty-table-header), and the integrations page is headed as the host's menu labels it.
describe('ux2 labels', () => {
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
});
