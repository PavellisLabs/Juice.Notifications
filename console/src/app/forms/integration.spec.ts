import { of, throwError } from 'rxjs';
import { IntegrationForm } from '../../../projects/juice-js/notifications-admin/src/lib/pages/integration-form';
import { byId, fieldErrors, fieldOf, formError, inner, refused, render, settle, shellErrorCount, submitForm, type } from './harness';

const kindOf = (channel: string, kind: string) => ({ channel, kind, signs: false, registersCallbacks: false });
const providers = [{ ...kindOf('webhook', 'webhook'), signs: true }, kindOf('email', 'sendgrid'), kindOf('email', 'smtp'), kindOf('chat', 'slack-webhook'),
  kindOf('chat', 'acme')];
const integration ={ key: 'hooks', channel: 'webhook', kind: 'webhook', settings: { a: 1 }, secretRef: 'env:HOOK', priority: 1, enabled: true, managedBy: 'api',
  updatedAt: '2026-11-28T00:00:00Z', targets: [] };

async function form(putIntegration = vi.fn(() => of(integration)), inputs: Record<string, unknown> = {}) {
  const f = await render(IntegrationForm, { putIntegration }, { providers, takenKeys: ['taken'], ...inputs });
  return { f, putIntegration };
}

/** Picks a provider as the select would. */
async function pickKind(f: Awaited<ReturnType<typeof render>>, kind: string) {
  inner(f)['draft'].kind = kind;
  inner(f)['kindChanged']();
  await settle(f);
}

/** A webhook, with the reference to the signing secret it needs (#90). */
async function pickWebhook(f: Awaited<ReturnType<typeof render>>) {
  await pickKind(f, 'webhook');
  await type(f, 'integration-secret-ref', 'env:HOOK');
}

const has = (f: Awaited<ReturnType<typeof render>>, id: string) => !!(f.nativeElement as HTMLElement).querySelector(`[data-testid="${id}"]`);

describe('integration form', () => {
  it('IntegrationForm_AllInvalid_ShowsEveryErrorAtOnce_EachInsideItsFormField', async () => {
    const { f, putIntegration } = await form();
    // Bad JSON (a kind of the deployment's own), a negative priority and an empty key.
    await pickKind(f, 'acme');
    await type(f, 'integration-settings', '{ "a": ');
    await type(f, 'integration-priority', '-3');
    await submitForm(f, 'integration-form');
    expect(putIntegration).not.toHaveBeenCalled();
    const errors = fieldErrors(f);
    expect(errors.map(e => e.pointer).sort()).toEqual(['/key', '/priority', '/settings']);
    expect(errors.every(e => e.inField && e.slot)).toBe(true);
    expect(errors.find(e => e.pointer === '/settings')!.text).toMatch(/^Settings: not JSON/);
    expect(errors.find(e => e.pointer === '/priority')!.text).toContain('Priority');
    // Each control says so: invalid, and described by its error.
    expect(byId(f, 'integration-key').getAttribute('aria-invalid')).toBe('true');
    expect(byId(f, 'integration-key').getAttribute('aria-describedby')).toBeTruthy();
    expect(formError(f)?.textContent).toContain('Fix the 3 marked fields.');
  });

  it('IntegrationForm_TakenKey_And_KeyThatIsNotAKey_AreErrorsOnTheKey', async () => {
    const { f, putIntegration } = await form();
    await pickWebhook(f);
    for (const bad of ['taken', ' Prod-1 ', 'a'.repeat(256), '<script>&"\'', 'bell\u0007']) {
      await type(f, 'integration-key', bad);
      await submitForm(f, 'integration-form');
      const errors = fieldErrors(f);
      expect(errors, `key ${JSON.stringify(bad)}`).toHaveLength(1);
      expect(errors[0].pointer).toBe('/key');
    }
    expect(putIntegration).not.toHaveBeenCalled();
    // A valid one, trimmed, is sent.
    await type(f, 'integration-key', '  prod-1 ');
    await submitForm(f, 'integration-form');
    expect(putIntegration).toHaveBeenCalledTimes(1);
    expect((putIntegration.mock.calls[0] as unknown[])[1]).toBe('prod-1');
  });

  it('Messages_AreEscaped_NeverMarkupInTheDocument', async () => {
    const { f } = await form();
    await pickKind(f, 'acme');
    await type(f, 'integration-key', '<img src=x onerror=alert(1)>');
    await type(f, 'integration-settings', '<script>alert(1)</script>');
    await submitForm(f, 'integration-form');
    expect((f.nativeElement as HTMLElement).querySelector('script, img[src="x"]')).toBeNull();
    expect(fieldErrors(f).length).toBeGreaterThan(0);
  });

  it('Save_ConcurrentChange_ConflictSummaryShowsReload_FieldsKeptAsTyped', async () => {
    const put = vi.fn(() => throwError(() => ({ status: 412, error: { status: 412, code: 'concurrent_change', detail: 'changed' } })));
    const reload = vi.fn();
    const { f } = await form(put, { existing: integration, reloadFn: reload });
    await type(f, 'integration-priority', '7');
    await submitForm(f, 'integration-form');
    expect(put).toHaveBeenCalledTimes(1);
    expect(formError(f)?.textContent).toContain('Someone changed this meanwhile');
    (byId(f, 'form-reload') as HTMLElement).click();
    expect(reload).toHaveBeenCalled();
    expect((byId(f, 'integration-priority') as HTMLInputElement).value).toBe('7');
    expect(fieldErrors(f)).toHaveLength(0);
  });

  it('DependencyDown_ZeroStatusOr503_OneFormSentence_NoFieldError', async () => {
    for (const failure of [{ status: 0, error: null }, { status: 503, error: { status: 503, title: 'Service Unavailable', detail: 'The store is down.' } }]) {
      const put = vi.fn(() => throwError(() => failure));
      const { f } = await form(put, { existing: integration });
      await submitForm(f, 'integration-form');
      expect(put).toHaveBeenCalledTimes(1);
      expect(fieldErrors(f)).toHaveLength(0);
      expect(shellErrorCount(f)).toBe(0);
      expect(formError(f)?.textContent).toMatch(failure.status === 0 ? /couldn't be reached/ : /store is down/);
    }
  });

  it('ApiProblem_FieldErrors_RenderInTheirFieldsNotBelowTheRow', async () => {
    const put = vi.fn(() => throwError(() => refused([
      { pointer: '/key', message: 'The key is reserved.' }, { pointer: '/settings/server', message: 'No such SMTP server.' },
      { pointer: '/secretRef', message: 'Not under an allowed scheme.' }, { pointer: '/elsewhere/0', message: 'Unplaced refusal.' }])));
    const { f } = await form(put, { existing: integration });
    await submitForm(f, 'integration-form');
    const errors = fieldErrors(f);
    const inFields = errors.filter(e => e.inField);
    expect(inFields.map(e => e.pointer).sort()).toEqual(['/key', '/secretRef', '/settings/server']);
    // The pointer no field shows is listed, with its pointer, never lost.
    const unplaced = errors.filter(e => !e.inField);
    expect(unplaced).toHaveLength(1);
    expect(unplaced[0].text).toContain('/elsewhere/0');
    expect(unplaced[0].text).toContain('Unplaced refusal.');
    // The summary counts all four, and never points below.
    expect(formError(f)?.textContent).toContain('Fix the 4 marked fields.');
    expect(formError(f)?.textContent).not.toMatch(/see below/i);
  });

  it('Summary_SaysSeeBelowNever_AndMatchesCount', async () => {
    const { f } = await form();
    await submitForm(f, 'integration-form');
    const shown = fieldErrors(f).length;
    expect(shown).toBeGreaterThan(1);
    expect(formError(f)!.textContent!.trim()).toBe(`Fix the ${shown} marked fields.`);
    expect(formError(f)!.textContent).not.toMatch(/below/i);
    // Fixing one lowers the count in the same sentence; none left, no sentence.
    await type(f, 'integration-key', 'k');
    expect(formError(f)!.textContent!.trim()).toBe(`Fix the ${shown - 1} marked field${shown - 1 === 1 ? '' : 's'}.`);
  });

  it('Summary_SameFontSizeAsFieldErrors_AndFirstInvalidFieldFocused', async () => {
    const { f } = await form();
    await pickKind(f, 'webhook');
    await type(f, 'integration-priority', '-1');
    await submitForm(f, 'integration-form');
    // The summary is small like the field errors (12px: .na-small, like the field's own error text).
    expect(formError(f)!.classList.contains('na-small')).toBe(true);
    // The first marked field in the document (the key, before the priority) has the focus.
    await new Promise(resolve => setTimeout(resolve, 10));
    expect(document.activeElement).toBe(byId(f, 'integration-key'));
  });

  it('Errors_SurviveTheBlurOfAFieldTypedBeforeTheSubmit', async () => {
    // The browser fires `change` on blur: the focus moving to the first marked field must not take another field's error away.
    const { f } = await form();
    await pickWebhook(f);
    await type(f, 'integration-priority', '-9');
    await submitForm(f, 'integration-form');
    byId(f, 'integration-priority').dispatchEvent(new Event('change', { bubbles: true }));
    await settle(f);
    expect(fieldErrors(f).map(e => e.pointer).sort()).toEqual(['/key', '/priority']);
  });

  it('Validate_ErrorsClearOnEdit_ReSubmitSendsOnce', async () => {
    const put = vi.fn(() => of(integration));
    const { f } = await form(put);
    await pickKind(f, 'acme');
    await submitForm(f, 'integration-form');
    expect(fieldErrors(f).map(e => e.pointer)).toEqual(['/key']);
    // Editing a field takes its own error away, nothing else.
    await type(f, 'integration-settings', '{}');
    expect(fieldErrors(f).map(e => e.pointer)).toEqual(['/key']);
    await type(f, 'integration-key', 'good-key');
    expect(fieldErrors(f)).toHaveLength(0);
    expect(formError(f)).toBeNull();
    await submitForm(f, 'integration-form');
    await settle(f);
    expect(put).toHaveBeenCalledTimes(1);
  });

  it('Settings_PerKind_FieldsShown_JsonOnlyForAKindThisAdminLacks', async () => {
    const { f } = await form();
    expect(has(f, 'integration-settings')).toBe(false);
    await pickKind(f, 'smtp');
    expect(['setting-server', 'setting-from', 'setting-fromName'].every(id => has(f, id))).toBe(true);
    expect(has(f, 'integration-settings')).toBe(false);
    // A webhook has no settings: no second URL to wonder about.
    await pickKind(f, 'webhook');
    expect(f.nativeElement.querySelector('[data-testid^="setting-"]')).toBeNull();
    expect(has(f, 'integration-settings')).toBe(false);
    await pickKind(f, 'acme');
    expect(has(f, 'integration-settings')).toBe(true);
    expect(f.nativeElement.querySelector('[data-testid^="setting-"]')).toBeNull();
  });

  it('Settings_EditWithKeysTheTableLacks_ShowsTheJsonBox_NothingDropped', async () => {
    const withExtra = await form(undefined, { existing: { ...integration, channel: 'email', kind: 'smtp', settings: { server: 'local', odd: 1 } } });
    expect(has(withExtra.f, 'integration-settings')).toBe(true);
    expect(has(withExtra.f, 'setting-server')).toBe(false);
    await submitForm(withExtra.f, 'integration-form');
    expect(withExtra.putIntegration).toHaveBeenCalledWith('t1', 'hooks', expect.objectContaining({ settings: { server: 'local', odd: 1 } }));
    const plain = await form(undefined, { existing: { ...integration, channel: 'email', kind: 'smtp', settings: { server: 'local' } } });
    expect(has(plain.f, 'integration-settings')).toBe(false);
    expect((byId(plain.f, 'setting-server') as HTMLInputElement).value).toBe('local');
  });

  it('Save_BuildsSettingsFromTheFields_AndTakesTheChannelFromTheProvider', async () => {
    const { f, putIntegration } = await form();
    await pickKind(f, 'sendgrid');
    await type(f, 'integration-key', 'mail');
    await type(f, 'setting-from', ' me@example.com ');
    inner(f)['values']['region'] = 'eu';
    await submitForm(f, 'integration-form');
    expect(putIntegration).toHaveBeenCalledWith('t1', 'mail', expect.objectContaining({ channel: 'email', kind: 'sendgrid',
      settings: { from: 'me@example.com', region: 'eu' } }));
  });

  it('Save_ARefusedSetting_IsShownWithTheSettingsFields_TheApiPointsAtSettingsOnly', async () => {
    const { f } = await form(vi.fn(() => throwError(() => refused([{ pointer: '/settings', message: 'settings.from: a sender is required.' }]))));
    await pickKind(f, 'smtp');
    await type(f, 'integration-key', 'mail');
    await submitForm(f, 'integration-form');
    const shown = fieldErrors(f);
    expect(shown).toHaveLength(1);
    expect(shown[0]).toMatchObject({ pointer: '/settings', inField: false });
    expect(shown[0].text).toContain('a sender is required.');
    // With the JSON box (a kind of the deployment's own) the box shows it once, as before.
    const { f: g } = await form(vi.fn(() => throwError(() => refused([{ pointer: '/settings', message: 'Bad.' }]))));
    await pickKind(g, 'acme');
    await type(g, 'integration-key', 'mail');
    await submitForm(g, 'integration-form');
    expect(fieldErrors(g)).toMatchObject([{ pointer: '/settings', inField: true }]);
  });

  it('Kind_Changed_TheAddressTypedForTheLastKindIsDropped_NoTargetIsMade', async () => {
    const putTarget = vi.fn(() => of({}));
    const g = await render(IntegrationForm, { putIntegration: vi.fn(() => of(integration)), putTarget }, { providers, takenKeys: [] });
    await pickKind(g, 'webhook');
    await type(g, 'integration-address', 'https://example.test/hook');
    await pickKind(g, 'acme');
    await type(g, 'integration-key', 'hooks');
    await submitForm(g, 'integration-form');
    expect(putTarget).not.toHaveBeenCalled();
  });

  it('FirstTarget_Webhook_IsMadeAfterTheChannel_UnderTheChannelsKey_AndOffersARoute', async () => {
    const putTarget = vi.fn(() => of({}));
    const g = await render(IntegrationForm, { putIntegration: vi.fn(() => of(integration)), putTarget }, { providers, takenKeys: [] });
    const out = vi.fn();
    g.componentInstance.saved.subscribe(out);
    await pickWebhook(g);
    await type(g, 'integration-key', 'hooks');
    await type(g, 'integration-address', 'https://example.test/hook');
    await submitForm(g, 'integration-form');
    expect(putTarget).toHaveBeenCalledWith('t1', 'hooks', 'hooks', { address: 'https://example.test/hook', addressRef: null, enabled: true });
    expect(out).toHaveBeenCalledWith({ integration, handoff: { routeTo: 'hooks' } });
  });

  it('FirstTarget_SecretUrlKinds_GoAsAnAddressReference', async () => {
    const putTarget = vi.fn(() => of({}));
    const g = await render(IntegrationForm, { putIntegration: vi.fn(() => of(integration)), putTarget }, { providers, takenKeys: [] });
    await pickKind(g, 'slack-webhook');
    expect(fieldOf(byId(g, 'integration-address'))!.textContent).toContain('Address reference');
    await type(g, 'integration-key', 'chat');
    await type(g, 'integration-address', 'env:SLACK_URL');
    await submitForm(g, 'integration-form');
    expect(putTarget).toHaveBeenCalledWith('t1', 'hooks', 'hooks', { address: null, addressRef: 'env:SLACK_URL', enabled: true });
  });

  it('FirstTarget_NoAddressOrNoTargets_MakesNoTarget', async () => {
    const putTarget = vi.fn(() => of({}));
    const g = await render(IntegrationForm, { putIntegration: vi.fn(() => of(integration)), putTarget }, { providers, takenKeys: [] });
    const out = vi.fn();
    g.componentInstance.saved.subscribe(out);
    await pickKind(g, 'acme');
    expect(has(g, 'integration-address')).toBe(false);
    await pickWebhook(g);
    await type(g, 'integration-key', 'hooks');
    await submitForm(g, 'integration-form');
    expect(putTarget).not.toHaveBeenCalled();
    expect(out).toHaveBeenCalledWith({ integration });
  });

  it('FirstTarget_Refused_TheChannelStays_TheTargetFormIsHandedOnWithTheAnswer', async () => {
    const answer = refused([{ pointer: '/address', message: 'Not an allowed host.' }]);
    const g = await render(IntegrationForm, { putIntegration: vi.fn(() => of(integration)), putTarget: () => throwError(() => answer) },
      { providers, takenKeys: [] });
    const out = vi.fn();
    g.componentInstance.saved.subscribe(out);
    await pickWebhook(g);
    await type(g, 'integration-key', 'hooks');
    await type(g, 'integration-address', 'https://example.test/hook');
    await submitForm(g, 'integration-form');
    expect(out).toHaveBeenCalledWith({ integration, handoff: { pendingTarget: { key: 'hooks', address: 'https://example.test/hook', addressRef: null,
      problem: { status: 400, error: answer.error } } } });
  });
});
