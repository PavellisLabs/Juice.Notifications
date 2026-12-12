import { ComponentFixture } from '@angular/core/testing';
import { Type } from '@angular/core';
import { of, throwError } from 'rxjs';
import { AllowlistPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/allowlist.page';
import { DeliveriesPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/deliveries.page';
import { DeliveryPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/delivery.page';
import { IntegrationForm } from '../../../projects/juice-js/notifications-admin/src/lib/pages/integration-form';
import { IntegrationPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/integration.page';
import { IntegrationsPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/integrations.page';
import { RoutesPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/routes.page';
import { problemText } from '../../../projects/juice-js/notifications-admin/src/lib/shared/ui';
import { byId, click, fieldErrors, hasId, render, root, settle, submitForm } from './harness';

// notifications-admin 0.5.1: the 2.1 UX re-audit's channel findings (#88 wording, #89 focus, #90 the channel page and form).
const now = '2026-12-07T00:00:00Z';
const target = { key: 'ops', address: 'https://hooks.example.com/ops', addressRef: null, enabled: true, managedBy: 'api', updatedAt: now };
const integration = { key: 'hooks', channel: 'webhook', kind: 'webhook', settings: {}, secretRef: 'env:HOOK', priority: 0, enabled: true, managedBy: 'api',
  updatedAt: now, targets: [target] };
const route = { key: 'r1', match: {}, targets: ['ops'], enabled: true, managedBy: 'api', updatedAt: now, digestSeconds: 0 };
const delivered = { items: [{ id: 'd1' }], next: null };

async function attached<T>(page: Type<T>, api: Record<string, unknown> = {}, inputs: Record<string, unknown> = {}) {
  const f = await render(page, api, inputs);
  document.body.appendChild(root(f));
  return f;
}
const focused = () => document.activeElement as HTMLElement | null;
const at = (f: ComponentFixture<unknown>, selector: string) => root(f).querySelector<HTMLElement>(selector)!;
async function press(f: ComponentFixture<unknown>, selector: string): Promise<void> {
  at(f, selector).click();
  await settle(f);
}

describe('notifications-admin 0.5.1 (#88, #89, #90)', () => {
  afterEach(() => document.body.replaceChildren());

  it('Channel_ThatDelivered_OffersNoDelete_AndSaysWhy', async () => {
    const deliveries = vi.fn(() => of(delivered));
    const f = await render(IntegrationPage, { integrations: () => of([integration]), deliveries }, { key: 'hooks' });
    expect(deliveries).toHaveBeenCalledWith('t1', { integration: 'hooks' }, null, 1);
    expect(byId(f, 'integration-delete').getAttribute('aria-disabled')).toBe('true');
    expect(byId(f, 'integration-delete').getAttribute('aria-describedby')).toBe('integration-in-use');
    expect(byId(f, 'integration-in-use').textContent).toContain('untick Enabled');
  });

  it('Channel_NeverDelivered_ConfirmsWithOneTarget_KeepAndFocus', async () => {
    const f = await attached(IntegrationPage, { integrations: () => of([integration]) }, { key: 'hooks' });
    expect(hasId(f, 'integration-in-use')).toBe(false);
    await click(f, 'integration-delete');
    expect(root(f).querySelector('.na-confirm')!.textContent).toContain('Delete hooks and its 1 target?');
    expect(focused()?.getAttribute('data-testid')).toBe('integration-delete-keep');
    await click(f, 'integration-delete-keep');
    expect(focused()?.getAttribute('data-testid')).toBe('integration-delete');
  });

  it('Channel_NoRouteSendsToIt_KeepsRouteAlerts_UntilOneDoes', async () => {
    const none = await render(IntegrationPage, { integrations: () => of([integration]) }, { key: 'hooks' });
    expect(byId(none, 'channel-ready').textContent).toContain('No route sends to this channel yet.');
    expect(byId(none, 'route-alerts').getAttribute('href')).toContain('target=ops');
    const routed = await render(IntegrationPage, { integrations: () => of([integration]), routes: () => of([route]) }, { key: 'hooks' });
    expect(hasId(routed, 'route-alerts')).toBe(false);
  });

  it('Channel_HeaderAndList_NameTheKind_HeadTheKeyChannel', async () => {
    const page = await render(IntegrationPage, { integrations: () => of([integration]) }, { key: 'hooks' });
    expect(root(page).querySelector('.na-actions > span')!.textContent).toBe('Webhook · priority 0');
    const list = await render(IntegrationsPage, { integrations: () => of([integration]) });
    expect([...byId(list, 'integrations').querySelectorAll('th')].map(th => th.textContent)).toEqual(
      ['Channel', 'Kind', 'Priority', 'State', 'Targets', 'Secret reference', 'Updated']);
    const cells = byId(list, 'integration-row').querySelectorAll('td');
    expect(cells[1].textContent).toBe('Webhook');
    expect(cells[0].classList.contains('na-nowrap') && cells[5].classList.contains('na-nowrap')).toBe(true);
    expect(byId(list, 'integrations').parentElement!.getAttribute('aria-label')).toBe('Channels');
  });

  it('Form_ProviderThatSigns_MarksTheSecretReferenceRequired_AndAsksForIt', async () => {
    const putIntegration = vi.fn(() => of(integration));
    const f = await render(IntegrationForm, { putIntegration }, { providers: [{ channel: 'webhook', kind: 'webhook', signs: true, registersCallbacks: false }] });
    const form = f.componentInstance as unknown as { draft: { kind: string; key: string }; kindChanged(): void };
    form.draft.kind = 'webhook';
    form.draft.key = 'hooks';
    form.kindChanged();
    await settle(f);
    expect(byId(f, 'integration-secret-ref').hasAttribute('required')).toBe(true);
    await submitForm(f, 'integration-form');
    expect(putIntegration).not.toHaveBeenCalled();
    expect(fieldErrors(f).map(e => e.pointer)).toContain('/secretRef');
  });

  it('Routes_DeleteConfirm_FocusesKeep_KeepReturns_ADeleteGoesToNewRoute', async () => {
    const routes = vi.fn(() => of([route]));
    const f = await attached(RoutesPage, { routes, deleteRoute: () => { routes.mockReturnValue(of([])); return of({}); } });
    await press(f, '[data-key="r1"] [data-testid="route-delete"]');
    expect(focused()).toBe(at(f, '[data-key="r1"] [data-testid="route-delete-keep"]'));
    await press(f, '[data-key="r1"] [data-testid="route-delete-keep"]');
    expect(focused()).toBe(at(f, '[data-key="r1"] [data-testid="route-delete"]'));
    await press(f, '[data-key="r1"] [data-testid="route-delete"]');
    await press(f, '[data-key="r1"] [data-testid="route-delete-confirm"]');
    expect(focused()?.getAttribute('data-testid')).toBe('route-new');
  });

  it('Allowlist_FormAndRemove_KeepFocus', async () => {
    const entry = { destination: '10.0.0.0/8', ports: [443], managedBy: 'api', updatedAt: now };
    const f = await attached(AllowlistPage, { allowlist: () => of([entry]) });
    await click(f, 'allow-new');
    expect(focused()?.getAttribute('data-testid')).toBe('allow-destination');
    const cancel = [...byId(f, 'allow-form').querySelectorAll<HTMLElement>('button')].find(b => b.textContent?.trim() === 'Cancel')!;
    cancel.click();
    await settle(f);
    expect(focused()?.getAttribute('data-testid')).toBe('allow-new');
    await click(f, 'allow-delete');
    expect(focused()?.getAttribute('data-testid')).toBe('allow-delete-keep');
    await click(f, 'allow-delete-keep');
    expect(focused()?.getAttribute('data-testid')).toBe('allow-delete');
  });

  it('LoadError_A503WithOnlyItsTitle_ReadsAsASentence_AndTheCountHides', async () => {
    // As HttpClient's HttpErrorResponse comes: error-like, the problem body in `error`.
    const unavailable = Object.assign(new Error('Http failure response: 503 Service Unavailable'), { status: 503, error: { title: 'Service Unavailable' } });
    expect(problemText(unavailable)).toBe('The service is unavailable (503).');
    expect(problemText({ status: 500, error: { title: 'Internal Server Error', detail: 'The store is read-only.' } })).toBe('The store is read-only.');
    // UX #111 M4: a proxy's HTML error page is never shown as the message.
    const html = '<html><head><title>503 Service Temporarily Unavailable</title></head><body><center><h1>503</h1></center></body></html>';
    expect(problemText({ status: 503, error: html, message: 'Http failure response: 503' })).toBe('The service is unavailable (503).');
    expect(problemText({ status: 500, error: `\n  ${html}` })).toBe('The service failed (500).');
    expect(problemText({ status: 404, error: html, message: 'Http failure response: 404 Not Found' })).toBe('Http failure response: 404 Not Found');
    expect(problemText({ status: 409, error: 'The key is taken.' })).toBe('The key is taken.');
    const page = await render(DeliveriesPage, { deliveries: () => throwError(() => Object.assign(new Error('Http failure response: 503'), { status: 503, error: html })) });
    expect(byId(page, 'deliveries-error').textContent).toContain('The service is unavailable (503).');
    expect(byId(page, 'deliveries-error').textContent).not.toContain('<html>');
    const f = await render(DeliveriesPage, { deliveries: () => throwError(() => unavailable) });
    expect(byId(f, 'deliveries-error').textContent).toContain('The service is unavailable (503).');
    expect(root(f).querySelector('.na-more')!.textContent).not.toContain('shown');
  });

  it('Delivery_ToASubscribersInbox_NamesAndLinksTheSubscriber', async () => {
    const detail = { delivery: { id: 'd1', requestId: null, type: null, channel: 'inbox', integration: 'inbox', destinationKey: 'k', status: 'delivered',
      attempts: 1, failovers: 0, createdAt: now, completedAt: now }, destinationSnapshot: '{"subscriber":"s1"}', templateVersion: 1, locale: 'en',
      rendererVersion: '1', providerMessageId: null, items: [], attempts: [] };
    const f = await render(DeliveryPage, { delivery: () => of(detail), subscriber: () => of({ id: 's1', name: 'Erin' }) }, { id: 'd1' });
    const to = byId(f, 'delivery-destination');
    expect(to.textContent!.replace(/\s+/g, ' ').trim()).toBe("Subscriber Erin's inbox");
    expect(to.querySelector('a')!.getAttribute('href')).toContain('subscribers/s1');
  });

  // An embedded host has no Subscribers page, so no route to read or link (0.5.3).
  it('Delivery_ToASubscribersInbox_Embedded_IdAsTextAndNoRead', async () => {
    const detail = { delivery: { id: 'd1', requestId: null, type: null, channel: 'inbox', integration: 'inbox', destinationKey: 'k', status: 'delivered',
      attempts: 1, failovers: 0, createdAt: now, completedAt: now }, destinationSnapshot: '{"subscriber":"s1"}', templateVersion: 1, locale: 'en',
      rendererVersion: '1', providerMessageId: null, items: [], attempts: [] };
    const subscriber = vi.fn(() => of({ id: 's1', name: 'Erin' }));
    const f = await render(DeliveryPage, { delivery: () => of(detail), subscriber }, { id: 'd1' }, undefined, true);
    const to = byId(f, 'delivery-destination');
    expect(to.textContent!.replace(/\s+/g, ' ').trim()).toBe("Subscriber s1's inbox");
    expect(to.querySelector('a')).toBeNull();
    expect(subscriber).not.toHaveBeenCalled();
  });
});
