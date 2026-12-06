import { ComponentFixture } from '@angular/core/testing';
import { Type } from '@angular/core';
import { Subject, of } from 'rxjs';
import { IntegrationPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/integration.page';
import { IntegrationsPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/integrations.page';
import { MutesPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/mutes.page';
import { RoutesPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/routes.page';
import { TypesPage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/types.page';
import { byId, click, render, root, settle, submitForm } from './harness';

const now = '2026-11-28T00:00:00Z';
const target = { key: 'ops', address: 'https://hooks.example.com/ops', addressRef: null, enabled: true, managedBy: 'api', updatedAt: now };
const integration = { key: 'hooks', channel: 'webhook', kind: 'webhook', settings: {}, secretRef: null, priority: 0, enabled: true, managedBy: 'api', updatedAt: now,
  targets: [target] };
const route = { key: 'r1', match: {}, targets: ['ops'], enabled: true, managedBy: 'api', updatedAt: now, digestSeconds: 0 };

/** A page in the document, as a user has it: focus is only real there. */
async function attached<T>(page: Type<T>, api: Record<string, unknown> = {}, inputs: Record<string, unknown> = {}) {
  const f = await render(page, api, inputs);
  document.body.appendChild(root(f));
  return f;
}

const focused = () => document.activeElement as HTMLElement | null;
const isTestId = (id: string) => focused()?.getAttribute('data-testid') === id;
const insideForm = (f: ComponentFixture<unknown>, id: string) => byId(f, id).contains(focused());

async function press(f: ComponentFixture<unknown>, el: HTMLElement): Promise<void> {
  el.click();
  await settle(f);
}
const cancelIn = (f: ComponentFixture<unknown>, form: string) =>
  [...byId(f, form).querySelectorAll<HTMLElement>('.na-actions button')].find(b => b.textContent?.trim() === 'Cancel')!;
const at = (f: ComponentFixture<unknown>, selector: string) => root(f).querySelector<HTMLElement>(selector)!;

describe('keyboard and 390 px (#68)', () => {
  afterEach(() => document.body.replaceChildren());

  it('TableScrollBox_IsAFocusableNamedRegion', async () => {
    const f = await render(RoutesPage);
    const box = byId(f, 'routes').parentElement!;
    expect(box.classList.contains('na-table-scroll')).toBe(true);
    expect(box.getAttribute('tabindex')).toBe('0');
    expect(box.getAttribute('role')).toBe('region');
    expect(box.getAttribute('aria-label')).toBe('Routes');
  });

  it('Routes_New_FocusesTheFirstField_CancelGoesBackToNew', async () => {
    const f = await attached(RoutesPage, { integrations: () => of([integration]) });
    await click(f, 'route-new');
    expect(isTestId('route-key')).toBe(true);
    await press(f, cancelIn(f, 'route-form'));
    expect(isTestId('route-new')).toBe(true);
  });

  it('Routes_EditFromARow_FocusesTheFirstEnabledField_CancelGoesBackToThatRowsEdit', async () => {
    const f = await attached(RoutesPage, { routes: () => of([route]), integrations: () => of([integration]) });
    await press(f, at(f, '[data-key="r1"] [data-testid="route-edit"]'));
    expect(insideForm(f, 'route-form')).toBe(true);
    expect(isTestId('route-key')).toBe(false); // the key is fixed on an edit: a disabled field is skipped
    await press(f, cancelIn(f, 'route-form'));
    expect(focused()).toBe(at(f, '[data-key="r1"] [data-testid="route-edit"]'));
  });

  it('Routes_SaveOfARowsEdit_GivesFocusToThatRowsEdit', async () => {
    const f = await attached(RoutesPage, { routes: () => of([route]), integrations: () => of([integration]), putRoute: () => of({}) });
    await press(f, at(f, '[data-key="r1"] [data-testid="route-edit"]'));
    await submitForm(f, 'route-form');
    expect(focused()).toBe(at(f, '[data-key="r1"] [data-testid="route-edit"]'));
  });

  it('Routes_SaveAfterTheRowIsGone_GivesFocusToNew', async () => {
    const routes = vi.fn(() => of([route]));
    const f = await attached(RoutesPage, { routes, integrations: () => of([integration]), putRoute: () => { routes.mockReturnValue(of([])); return of({}); } });
    await press(f, at(f, '[data-key="r1"] [data-testid="route-edit"]'));
    await submitForm(f, 'route-form');
    expect(root(f).querySelector('[data-key="r1"]')).toBeNull();
    expect(isTestId('route-new')).toBe(true);
  });

  it('Routes_SaveFinishingAfterThePageIsDestroyed_DoesNotThrow', async () => {
    const saved = new Subject<unknown>();
    const f = await attached(RoutesPage, { routes: () => of([route]), integrations: () => of([integration]), putRoute: () => saved });
    await press(f, at(f, '[data-key="r1"] [data-testid="route-edit"]'));
    await submitForm(f, 'route-form');
    f.destroy();
    expect(() => { saved.next({}); saved.complete(); }).not.toThrow();
    await new Promise(resolve => setTimeout(resolve, 5));
  });

  it('Integrations_New_FocusesTheForm_CancelGoesBackToNew', async () => {
    const f = await attached(IntegrationsPage, { integrations: () => of([integration]) });
    await click(f, 'integration-new');
    expect(at(f, 'na-integration-form').contains(focused())).toBe(true);
    await press(f, at(f, 'na-integration-form .na-actions button[type="button"]'));
    expect(isTestId('integration-new')).toBe(true);
  });

  it('Mutes_New_FocusesTheForm_CancelGoesBackToNew', async () => {
    const f = await attached(MutesPage);
    await click(f, 'mute-new');
    expect(insideForm(f, 'mute-form')).toBe(true);
    await press(f, cancelIn(f, 'mute-form'));
    expect(isTestId('mute-new')).toBe(true);
  });

  it('IntegrationTargets_AddAndEdit_FocusTheForm_CancelGoesBackToTheOpener', async () => {
    const f = await attached(IntegrationPage, { integrations: () => of([integration]) }, { key: 'hooks' });
    await click(f, 'target-new');
    expect(isTestId('target-key')).toBe(true);
    await press(f, cancelIn(f, 'target-form'));
    expect(isTestId('target-new')).toBe(true);

    await click(f, 'target-edit');
    expect(insideForm(f, 'target-form')).toBe(true);
    await press(f, cancelIn(f, 'target-form'));
    expect(focused()).toBe(at(f, '[data-key="ops"] [data-testid="target-edit"]'));
  });

  it('Types_KeyCell_DoesNotWrap', async () => {
    const f = await render(TypesPage, { types: () => of([{ key: 'order.paid', name: 'Paid', version: 1, application: 'shop', channels: [] }]) });
    expect(at(f, '[data-testid="type-row"] td').classList.contains('na-nowrap')).toBe(true);
  });
});
