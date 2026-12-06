import { Router } from '@angular/router';
import { of } from 'rxjs';
import { IntegrationPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/integration.page';
import { IntegrationsPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/integrations.page';
import { RoutesPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/routes.page';
import { TestBed } from '@angular/core/testing';
import { byId, click, fieldErrors, hasId, inner, refused, render, root, settle, submitForm, type } from './harness';

const now = '2026-11-28T00:00:00Z';
const URL = 'https://example.test/hook';
const providers = [{ channel: 'webhook', kind: 'webhook', signs: true, registersCallbacks: false }];
const hooks = { key: 'hooks', channel: 'webhook', kind: 'webhook', settings: {}, secretRef: 'env:HOOK', priority: 0, enabled: true, managedBy: 'api', updatedAt: now,
  targets: [{ key: 'hooks', address: URL, addressRef: null, enabled: true, managedBy: 'api', updatedAt: now }] };

describe('route setup in one pass (#164)', () => {
  afterEach(() => vi.restoreAllMocks());

  it('IntegrationsPage_NewChannel_SaysChannel_AndTheHandOffUrlHoldsNoAddress', async () => {
    const putIntegration = vi.fn(() => of({ ...hooks, targets: [] }));
    const putTarget = vi.fn(() => of({}));
    const f = await render(IntegrationsPage, { putIntegration, putTarget, providers: () => of(providers) });
    expect(byId(f, 'integration-new').textContent).toContain('New channel');
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    await click(f, 'integration-new');
    expect(root(f).querySelector('h2')!.textContent).toContain('New channel');
    // The provider, its key, the secret reference and the URL: the four inputs.
    const component = (f.debugElement.query(el => el.name === 'na-integration-form')).componentInstance as { draft: { kind: string }; kindChanged(): void };
    component.draft.kind = 'webhook';
    component.kindChanged();
    await settle(f);
    await type(f, 'integration-key', 'hooks');
    await type(f, 'integration-secret-ref', 'env:HOOK');
    await type(f, 'integration-address', URL);
    await submitForm(f, 'integration-form');
    expect(putTarget).toHaveBeenCalledTimes(1);
    expect(navigate).toHaveBeenCalledTimes(1);
    const [commands, extras] = navigate.mock.calls[0] as unknown as [unknown[], { state?: unknown; queryParams?: unknown }];
    expect(commands.at(-1)).toBe('hooks');
    expect(extras.state).toEqual({ routeTo: 'hooks' });
    // Not in the URL's parts, and not in a query string: histories, logs and Referer would keep it.
    expect(JSON.stringify([commands, extras.queryParams])).not.toContain('example.test');
  });

  it('IntegrationPage_AfterACreate_OffersARouteByTheTargetKeyOnly', async () => {
    vi.spyOn(Router.prototype, 'getCurrentNavigation').mockReturnValue({ extras: { state: { routeTo: 'hooks' } } } as never);
    const f = await render(IntegrationPage, { integrations: () => of([hooks]), providers: () => of(providers) }, { key: 'hooks' });
    expect(byId(f, 'channel-ready').textContent).toContain('Channel ready.');
    const link = byId(f, 'route-alerts');
    expect(link.textContent).toContain('Route alerts to it');
    expect(link.getAttribute('href')).toMatch(/routes\?target=hooks$/);
    expect(link.getAttribute('href')).not.toContain('example.test');
    expect(root(f).textContent).toContain('Where this channel delivers. Routes send to these.');
  });

  it('IntegrationPage_TargetRefusedAfterTheCreate_OpensTheTargetFormFilledWithTheAnswerOnItsField', async () => {
    const answer = refused([{ pointer: '/address', message: 'Not an allowed host.' }]);
    const pendingTarget = { key: 'hooks', address: URL, addressRef: null, problem: { status: 400, error: answer.error } };
    vi.spyOn(Router.prototype, 'getCurrentNavigation').mockReturnValue({ extras: { state: { pendingTarget } } } as never);
    history.replaceState({ pendingTarget }, '');
    const f = await render(IntegrationPage, { integrations: () => of([{ ...hooks, targets: [] }]), providers: () => of(providers) }, { key: 'hooks' });
    expect(hasId(f, 'target-form')).toBe(true);
    expect((byId(f, 'target-address') as HTMLInputElement).value).toBe(URL);
    expect((byId(f, 'target-key') as HTMLInputElement).value).toBe('hooks');
    expect(fieldErrors(f)).toMatchObject([{ pointer: '/address', text: 'Not an allowed host.', inField: true }]);
    expect(hasId(f, 'channel-ready')).toBe(false);
    // Shown once: Back, Forward or a reload would replay the history state, so it is cleared once read.
    expect(history.state?.pendingTarget).toBeUndefined();
  });

  it('RoutesPage_HandedATarget_OpensNewRouteFilledOnce_AdminStillPressesCreate', async () => {
    const putRoute = vi.fn(() => of({}));
    const navigate = vi.spyOn(Router.prototype, 'navigate').mockResolvedValue(true);
    const f = await render(RoutesPage, { putRoute, integrations: () => of([hooks]) }, { target: 'hooks' });
    // The parameter is dropped once applied, so a reload doesn't open New route again.
    expect(navigate).toHaveBeenCalledTimes(1);
    expect(navigate).toHaveBeenCalledWith([], { queryParams: { target: null }, queryParamsHandling: 'merge', replaceUrl: true });
    expect(hasId(f, 'route-form')).toBe(true);
    expect((byId(f, 'route-key') as HTMLInputElement).value).toBe('alerts-to-hooks');
    expect((byId(f, 'match-types') as HTMLInputElement).value).toBe('*.alert.*');
    expect(inner(f)['draft'].targets).toEqual(['hooks']);
    expect(putRoute).not.toHaveBeenCalled();
    await submitForm(f, 'route-form');
    expect(putRoute).toHaveBeenCalledWith('t1', 'alerts-to-hooks', expect.objectContaining({ match: { type: '*.alert.*' }, targets: ['hooks'] }));
  });

  it('RoutesPage_WithoutATarget_OpensNothing', async () => {
    const f = await render(RoutesPage, { integrations: () => of([hooks]) });
    expect(hasId(f, 'route-form')).toBe(false);
  });
});
