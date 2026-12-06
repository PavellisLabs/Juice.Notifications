import { Type } from '@angular/core';
import { ComponentFixture } from '@angular/core/testing';
import { of } from 'rxjs';
import { AdminRight } from '../../../projects/juice-js/notifications-admin/src/lib/core/pages';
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
    groupChosen: false, priority: 'normal', mandatory: false, externalRecipients: false, correlation: '', schema: {}, serviceType: false, versions: [],
    channels: [{ channel: 'email', declared: true, overridden: true, locales: [{ locale: 'en', declared: true, overridden: true }] }] }),
  template: () => of(tpl), preview: () => of({ channel: 'email', content: null, error: null, data: null }) }, { key: 'order.paid' },
    ['template-save', 'template-revert', 'template-remove']],
  ['settings', SettingsPage, {}, {}, ['settings-save']],
];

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
      expect(button.hasAttribute('disabled'), `${id} disabled`).toBe(true);
      expect(button.getAttribute('aria-describedby'), `${id} describedby`).toBe(shown[0].id);
    }
  });

  it.each(pages)('%s_ConfigureRight_Enabled_NoReason', async (_name, page, api, inputs, controls) => {
    const f = await render(page, api, inputs);
    expect(reasons(f)).toHaveLength(0);
    for (const id of controls) {
      const button = byId(f, id);
      expect(button.getAttribute('aria-describedby'), `${id} describedby`).toBeNull();
      if (!idle.has(id)) expect(button.hasAttribute('disabled'), `${id} enabled`).toBe(false);
    }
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
