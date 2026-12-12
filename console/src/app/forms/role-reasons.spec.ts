import { Type } from '@angular/core';
import { ComponentFixture } from '@angular/core/testing';
import { of } from 'rxjs';
import { AdminRight } from '../../../projects/juice-js/notifications-admin/src/lib/core/pages';
import { AllowlistPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/allowlist.page';
import { CorrelationPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/correlation.page';
import { DeliveriesPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/deliveries.page';
import { DeliveryPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/delivery.page';
import { EscalationPoliciesPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/escalation-policies.page';
import { IntegrationPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/integration.page';
import { IntegrationsPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/integrations.page';
import { MutesPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/mutes.page';
import { RoutesPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/routes.page';
import { SettingsPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/settings.page';
import { TypePage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/type.page';
import { byId, render, root } from './harness';

const NOW = '2026-11-28T00:00:00Z';
const target = { key: 'ops', address: 'https://hooks.example.com/ops', addressRef: null, enabled: true, managedBy: 'api', updatedAt: NOW };
const integration = { key: 'hooks', channel: 'webhook', kind: 'webhook', settings: {}, secretRef: 'env:HOOK', priority: 0, enabled: true, managedBy: 'api',
  updatedAt: NOW, targets: [target] };
const provider = { channel: 'webhook', kind: 'webhook', signs: true, registersCallbacks: true };
const tpl = { type: 'order.paid', typeVersion: 1, channel: 'email', locale: 'en', application: 'Hi', tenant: 'Hi', tenantVersion: 1, updatedAt: NOW };

/** A page, the API it reads, its inputs, and the controls an operator (no configure right) must see disabled. */
const pages: [string, Type<unknown>, Record<string, unknown>, Record<string, unknown>, string[]][] = [
  ['routes', RoutesPage, { routes: () => of([{ key: 'all', match: {}, targets: [], enabled: true, managedBy: 'api', updatedAt: NOW, digestSeconds: 0 }]) }, {},
    ['route-new', 'route-edit', 'route-delete']],
  ['delivery channels', IntegrationsPage, { integrations: () => of([integration]) }, {}, ['integration-new']],
  ['channel', IntegrationPage, { integrations: () => of([integration]), providers: () => of([provider]) }, { key: 'hooks' },
    ['integration-callbacks', 'integration-delete', 'target-new', 'target-edit', 'target-delete']],
  ['mutes', MutesPage, { mutes: () => of([{ id: 'm1', match: {}, startsAt: NOW, endsAt: null, reason: null, createdBy: null, createdAt: NOW,
    cancelledAt: null, appliesToMandatory: false }]) }, {}, ['mute-new', 'mute-cancel']],
  ['template', TypePage, { type: () => of({ key: 'order.paid', application: 'shop', version: 1, name: 'Paid', category: 'c', displayGroup: 'g', group: 'g',
    groupChosen: false, priority: 'normal', mandatory: false, externalRecipients: false, inbox: true, correlation: '', schema: {}, serviceType: false, versions: [],
    channels: [{ channel: 'email', declared: true, overridden: true, locales: [{ locale: 'en', declared: true, overridden: true }] }] }),
  template: () => of(tpl), preview: () => of({ channel: 'email', content: null, error: null, data: null }) }, { key: 'order.paid' },
    ['template-save', 'template-revert', 'template-remove']],
  ['settings', SettingsPage, {}, {}, ['settings-save']],
  ['allowlist', AllowlistPage, { allowlist: () => of([{ destination: '10.0.0.1', ports: [], managedBy: 'api', updatedAt: NOW }]) }, {},
    ['allow-new', 'allow-edit', 'allow-delete']],
  ['escalation policies', EscalationPoliciesPage, { escalationPolicies: () => of([{ key: 'p1', steps: [], stopOnAcknowledge: true, managedBy: 'api', updatedAt: NOW }]) },
    {}, ['policy-new', 'policy-edit', 'policy-delete']],
  ['correlation', CorrelationPage, { correlation: () => of({ key: 'c1', state: 'open', acknowledgedBy: null, acknowledgedAt: null, resolvedAt: null, resolvedBy: null,
    outcome: null, reopenedAt: null, createdAt: NOW, lastRequestAt: NOW, notifications: [], recipients: {}, deliveries: {} }) }, { application: 'shop', key: 'c1' },
    ['acknowledge', 'resolve', 'cancel']],
];

/** Every write the API has: a role-disabled control must make none of them. */
const writes = vi.fn(() => of(undefined));
const writeApi = Object.fromEntries(['putIntegration', 'deleteIntegration', 'registerCallbacks', 'putTarget', 'deleteTarget', 'putRoute', 'deleteRoute', 'addMute',
  'cancelMute', 'putEscalationPolicy', 'deleteEscalationPolicy', 'putSettings', 'putAllowlistEntry', 'deleteAllowlistEntry', 'putTemplate', 'deleteTemplate',
  'changeCorrelation'].map(name => [name, writes]));

const reasons = (f: ComponentFixture<unknown>) => [...root(f).querySelectorAll('na-needs-role')].filter(e => !(e as HTMLElement).hidden);
// Save and Revert are off for an admin too until the text is edited.
const idle = new Set(['template-save', 'template-revert']);

describe('a role-gated control', () => {
  it.each(pages)('%s_NoConfigureRight_ShownDisabled_PointingAtTheReason', async (_name, page, api, inputs, controls) => {
    const f = await render(page, api, inputs, ['read', 'operate'] as AdminRight[]);
    const shown = reasons(f);
    expect(shown).toHaveLength(1);
    expect(shown[0].textContent).toContain('Changing this needs the tenant admin role.');
    for (const id of controls) {
      const button = byId(f, id);
      expect(button.getAttribute('aria-disabled'), `${id} disabled`).toBe('true');
      expect(button.getAttribute('aria-describedby'), `${id} describedby`).toBe(shown[0].id);
    }
  });

  it.each(pages)('%s_ConfigureRight_Enabled_NoReason', async (_name, page, api, inputs, controls) => {
    const f = await render(page, api, inputs);
    expect(reasons(f)).toHaveLength(0);
    for (const id of controls) {
      const button = byId(f, id);
      // The reference stays; the reason it names is empty for an admin, so it describes nothing.
      expect(root(f).querySelector(`#${button.getAttribute('aria-describedby')}`)?.textContent?.trim() ?? '', `${id} describedby`).toBe('');
      if (!idle.has(id)) expect(button.getAttribute('aria-disabled'), `${id} enabled`).not.toBe('true');
    }
  });

  it.each(pages)('%s_NoConfigureRight_DisabledControlsReachableAndInert', async (_name, page, api, inputs, controls) => {
    writes.mockClear();
    const f = await render(page, { ...api, ...writeApi }, inputs, ['read', 'operate'] as AdminRight[]);
    const before = root(f).innerHTML;
    for (const id of controls) {
      const button = byId(f, id);
      expect(button.hasAttribute('disabled'), `${id} not natively disabled`).toBe(false);
      expect(button.getAttribute('aria-disabled'), `${id} aria-disabled`).toBe('true');
      expect(button.tabIndex, `${id} tabIndex`).toBeGreaterThanOrEqual(0);
      const reason = root(f).querySelector<HTMLElement>(`#${button.getAttribute('aria-describedby')}`);
      expect(reason?.textContent, `${id} reason`).toContain('Changing this needs the tenant admin role.');
      // A click is what the directive stops. A browser turns Enter and Space on the button, and Enter in a field (implicit submission through
      // the default button), into that click; jsdom doesn't, so only the click is tested here (the no-access journey presses Enter for real).
      button.click();
      f.detectChanges();
      expect(root(f).innerHTML, `${id} changed the page`).toBe(before);
    }
    expect(writes).not.toHaveBeenCalled();
  });

  it('Settings_NoConfigureRight_FieldsDisabled', async () => {
    const f = await render(SettingsPage, {}, {}, ['read', 'operate']);
    for (const id of ['settings-storm-threshold', 'settings-request-days', 'settings-content-days']) {
      expect(byId(f, id).hasAttribute('disabled'), id).toBe(true);
    }
  });

  it('Routes_NoConfigureRight_DisabledNewRoute_OpensNoForm', async () => {
    const f = await render(RoutesPage, {}, {}, ['read']);
    byId(f, 'route-new').click();
    f.detectChanges();
    expect(root(f).querySelector('[data-testid="route-form"]')).toBeNull();
  });
});

/** Retry and Replay need the operate right (#82): a reader sees them disabled, pointing at the operator reason, and pressing does nothing. */
describe('an operate-gated control', () => {
  const delivery = { id: 'd1', requestId: 'r1', type: 'app.thing', channel: 'webhook', integration: 'hooks', destinationKey: 'it:1', status: 'failed',
    attempts: 1, failureCategory: 'destination', lastError: '404', createdAt: NOW, firstAttemptAt: NOW, completedAt: NOW, failovers: 0 };
  const operates = vi.fn(() => of({ status: 'queued', replays: 1, replayed: 1 }));
  const operatePages: [string, Type<unknown>, Record<string, unknown>, Record<string, unknown>, string][] = [
    ['delivery', DeliveryPage, { delivery: () => of({ delivery, destinationSnapshot: '{}', templateVersion: 1, locale: 'en', rendererVersion: 'x',
      providerMessageId: null, items: [], attempts: [] }), retry: operates }, { id: 'd1' }, 'retry'],
    ['deliveries', DeliveriesPage, { deliveries: () => of({ items: [delivery], next: null }), replay: operates }, { status: 'failed' }, 'replay'],
  ];

  it.each(operatePages)('%s_NoOperateRight_ShownDisabled_PointingAtTheOperatorReason_Inert', async (_name, page, api, inputs, id) => {
    operates.mockClear();
    const f = await render(page, api, inputs, ['read'] as AdminRight[]);
    const shown = reasons(f);
    expect(shown).toHaveLength(1);
    expect(shown[0].textContent?.trim()).toBe('This needs the operator role.');
    const button = byId(f, id);
    expect(button.getAttribute('aria-disabled')).toBe('true');
    expect(button.getAttribute('aria-describedby')).toBe(shown[0].id);
    expect(button.tabIndex).toBeGreaterThanOrEqual(0);
    const before = root(f).innerHTML;
    button.click();
    f.detectChanges();
    expect(root(f).innerHTML).toBe(before);
    expect(operates).not.toHaveBeenCalled();
  });

  it.each(operatePages)('%s_OperateRight_Enabled_NoReason', async (_name, page, api, inputs, id) => {
    const f = await render(page, api, inputs, ['read', 'operate'] as AdminRight[]);
    expect(reasons(f)).toHaveLength(0);
    expect(byId(f, id).getAttribute('aria-disabled')).not.toBe('true');
  });
});
