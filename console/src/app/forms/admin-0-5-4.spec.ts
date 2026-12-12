import { of } from 'rxjs';
import { DeliveriesPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/deliveries.page';
import { byId, render, settle } from './harness';

const empty = { deliveries: () => of({ items: [], next: null }) };

describe('notifications-admin 0.5.4', () => {
  it('Deliveries_FiltersToggle_CountsTheFiltersInForce', async () => {
    const f = await render(DeliveriesPage, empty, { status: 'failed', type: 'order.paid' });
    expect(byId(f, 'filters-toggle').textContent!.trim()).toBe('Filters (2)');
    const none = await render(DeliveriesPage, empty);
    expect(byId(none, 'filters-toggle').textContent!.trim()).toBe('Filters');
  });

  it('Deliveries_FiltersToggle_OpensAndClosesTheForm', async () => {
    const f = await render(DeliveriesPage, empty);
    const toggle = byId(f, 'filters-toggle'), form = byId(f, 'delivery-filters');
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    expect(toggle.getAttribute('aria-controls')).toBe(form.id);
    expect(form.classList.contains('na-open')).toBe(false);
    toggle.click(); await settle(f);
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    expect(form.classList.contains('na-open')).toBe(true);
  });
});
