import { DatePipe, JsonPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { NotificationsAdminApi } from '../core/api.service';
import { Resolver } from '../core/models';
import { FormErrors, FormErrorsComponent, NaFieldError, Pending, SECRET_REF_HINT, keyIssue, managedNote, rowAction, submit, validateAll, whenChanged } from '../shared/forms';
import { apiResource } from '../shared/resource';
import { LoadError, NaTableScroll, problemText } from '../shared/ui';
import { PageHeader } from '@juice-js/layout';
import { JuiceField, JuiceFieldError, JuiceInput, JuiceSelect, JuiceOption, JuiceButton, JuiceProgress, JuiceCheckbox } from '@juice-js/ui';

/** What each kind's `settings` hold, as a new resolver's starting point. */
const RESOLVER_SETTINGS: Record<string, Record<string, unknown>> = { identity: { directory: '' }, local: {}, topic: {} };

/** What each kind reads, for the form's hint. */
const KIND_HINTS: Record<string, string> = {
  identity: "People, groups and roles from one of the deployment's identity directories (settings.directory names it).",
  local: 'Local users and local groups, kept on the subscribers and groups pages.',
  topic: "Topics' subscribers, kept on the topics page.",
};

/**
 * The tenant's recipient resolvers (design §6.1, D20): a request names people (`user`, `group`, `role`, `topic`) through one of these by
 * its key, and the resolver says who they are. Each is one of the deployment's kinds and handles some of the recipient kinds that kind can.
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [NaTableScroll, PageHeader, DatePipe, JsonPipe, FormsModule, LoadError, NaFieldError, FormErrorsComponent, JuiceField, JuiceFieldError, JuiceInput, JuiceSelect, JuiceOption, JuiceButton, JuiceProgress, JuiceCheckbox],
  template: `
    <jc-page-header title="Resolvers">
      @if (!editing()) {
        <button juiceButton variant="primary" type="button" (click)="edit(null)" [disabled]="!resolvers.hasValue() || !kinds.hasValue()" data-testid="resolver-new">New resolver</button>
      }
      <button juiceButton type="button" (click)="reload()" data-testid="refresh">Refresh</button></jc-page-header>
    <p class="na-hint">A request names people through one of these: <code>{{ example }}</code>. Routes and addresses need none.</p>
    @if (editing(); as e) {
      <form class="na-form na-card" (ngSubmit)="save()" data-testid="resolver-form">
        <h2>{{ e.isNew ? 'New resolver' : 'Resolver ' + draft.key }}</h2>
        <!-- Made afresh on each edit: ngModel writes nothing to a select whose model value is unchanged. -->
        @for (g of [generation()]; track g) {
        <div class="na-form-grid">
          <juice-field class="na-field-md" label="Key" hint="Requests name it.">
            <input juiceInput name="key" [(ngModel)]="draft.key" [disabled]="!e.isNew" required data-testid="resolver-key" [naError]="errors" naPointer="/key">
            @for (m of errors.of('/key'); track $index) { <juice-field-error data-testid="field-error" [attr.data-pointer]="m.pointer">{{ m.message }}</juice-field-error> }
          </juice-field>
          <juice-field class="na-field-md" label="Kind" [hint]="e.isNew ? '' : 'Fixed: another kind is another resolver.'">
            <juice-select name="kind" [(ngModel)]="draft.kind" (ngModelChange)="kindChanged()" [disabled]="!e.isNew" required data-testid="resolver-kind"
              [naError]="errors" naPointer="/kind">
              @for (k of kindOptions(); track k.kind) {
                <juice-option [value]="k.kind">{{ k.kind }}@if (k.unlisted) { <span class="na-muted"> (not in this deployment)</span> }</juice-option>
              }
            </juice-select>
            @for (m of errors.of('/kind'); track $index) { <juice-field-error data-testid="field-error" [attr.data-pointer]="m.pointer">{{ m.message }}</juice-field-error> }
          </juice-field>
          <label class="na-check" data-testid="resolver-enabled"><input type="checkbox" juiceCheckbox name="enabled" [(ngModel)]="draft.enabled"> Enabled</label>
        </div>
        }
        @if (kindHint()) { <p class="na-hint">{{ kindHint() }}</p> }
        <div class="na-actions" data-testid="resolver-handles">
          <span class="na-small">Handles</span>
          @for (h of handleOptions(); track h) {
            <label class="na-check"><input type="checkbox" juiceCheckbox [name]="'handles-' + h" [ngModel]="draft.handles.includes(h)" (ngModelChange)="toggle(h, $event)" [attr.data-handle]="h"> {{ h }}</label>
          } @empty { <span class="na-muted na-small">Pick a kind.</span> }
        </div>
        @for (m of errors.of('/handles'); track $index) { <div class="na-error na-small" data-testid="field-error" [attr.data-pointer]="m.pointer">{{ m.message }}</div> }
        <div class="na-form-grid">
          <juice-field class="na-field-full" label="Settings (JSON)">
            <textarea juiceInput name="settings" [(ngModel)]="draft.settings" rows="4" spellcheck="false" data-testid="resolver-settings"
              [naError]="errors" naPointer="/settings"></textarea>
            @for (m of errors.of('/settings'); track $index) { <juice-field-error data-testid="field-error" [attr.data-pointer]="m.pointer">{{ m.message }}</juice-field-error> }
          </juice-field>
          <juice-field class="na-field-full" label="Secret reference" hint="Only if the kind needs one. {{ secretHint }}">
            <input juiceInput name="secretRef" [(ngModel)]="draft.secretRef" autocomplete="off" spellcheck="false" data-testid="resolver-secret-ref"
              [naError]="errors" naPointer="/secretRef">
            @for (m of errors.of('/secretRef'); track $index) { <juice-field-error data-testid="field-error" [attr.data-pointer]="m.pointer">{{ m.message }}</juice-field-error> }
          </juice-field>
        </div>
        <na-form-errors [errors]="errors" [shown]="shown" [reload]="reloadFn" />
        <div class="na-actions">
          <button juiceButton variant="primary" type="submit" [disabled]="busy()" data-testid="resolver-save">{{ e.isNew ? 'Create' : 'Save' }}</button>
          <button juiceButton variant="ghost" type="button" (click)="editing.set(null)">Cancel</button>
        </div>
      </form>
    }
    @if (resolvers.isLoading()) { <juice-progress /> }
    @if (resolvers.error()) { <na-load-error data-testid="resolvers-error" [message]="error()" (retry)="reload()" /> }
    @if (kinds.error()) { <p class="na-error" data-testid="resolver-kinds-error">The deployment's resolver kinds couldn't be read, so none can be added: {{ kindsError() }}</p> }
    <div class="na-table-scroll" naTableScroll="Resolvers"><table class="na-table" data-testid="resolvers">
      <thead><tr><th>Resolver</th><th>Kind</th><th>Handles</th><th>Settings</th><th>Secret</th><th>State</th><th>Updated</th><th><span class="jc-sr-only">Actions</span></th></tr></thead>
      <tbody>
        @for (r of resolvers.value() ?? []; track r.key) {
          <tr data-testid="resolver-row" [attr.data-key]="r.key">
            <td class="na-mono">{{ r.key }}@if (r.managedBy === 'config') { <div class="na-muted na-small">from configuration</div> }</td>
            <td>{{ r.kind }}@if (kinds.hasValue() && !installed(r.kind)) { <div class="na-error na-small">not in this deployment</div> }</td>
            <td>{{ r.handles.join(', ') }}</td>
            <td><code class="na-small">{{ r.settings | json }}</code></td>
            <td class="na-mono na-small">{{ r.secretRef ?? '—' }}</td>
            <td>{{ r.enabled ? 'enabled' : 'disabled' }}</td>
            <td class="na-nowrap">{{ r.updatedAt | date: 'MMM d, HH:mm' }}</td>
            <td class="na-nowrap">
              @if (r.managedBy === 'api') {
                <button juiceButton variant="ghost" type="button" (click)="edit(r)" [disabled]="!kinds.hasValue()" data-testid="resolver-edit">Edit</button>
                @if (confirming() === r.key) {
                  <span class="na-confirm">Requests naming it reach nobody through it.
                    <button juiceButton variant="primary" type="button" (click)="delete(r.key)" [disabled]="busy()" data-testid="resolver-delete-confirm">Delete</button>
                    <button juiceButton variant="ghost" type="button" (click)="confirming.set(null)">Keep</button></span>
                } @else {
                  <button juiceButton variant="ghost" type="button" (click)="confirming.set(r.key)" data-testid="resolver-delete">Delete…</button>
                }
              } @else { <span class="na-muted na-small" [title]="note(r)">read only</span> }
            </td>
          </tr>
        } @empty { @if (!resolvers.isLoading() && !resolvers.error()) { <tr><td colspan="8" class="na-muted">No resolvers yet: requests can name routes and addresses only.</td></tr> } }
      </tbody>
    </table></div>
    @if (rowError()) { <p class="na-error" data-testid="resolver-row-error">{{ rowError() }}</p> }`,
})
export class ResolversPage {
  private readonly api = inject(NotificationsAdminApi);
  readonly tenantId = input.required<string>();

  protected readonly resolvers = apiResource({ params: () => this.tenantId(), stream: ({ params }) => this.api.resolvers(params) });
  protected readonly kinds = apiResource({ params: () => this.tenantId(), stream: ({ params }) => this.api.resolverKinds(params) });
  protected readonly error = computed(() => problemText(this.resolvers.error()));
  protected readonly kindsError = computed(() => problemText(this.kinds.error()));
  protected readonly secretHint = SECRET_REF_HINT;
  protected readonly example = '{ "kind": "user", "id": "ann", "resolver": "people" }';
  protected readonly shown = ['/key', '/kind', '/handles', '/settings', '/secretRef'];
  protected readonly errors = new FormErrors();
  protected readonly editing = signal<{ isNew: boolean; stored: Resolver | null } | null>(null);
  protected readonly busy = signal(false);
  protected readonly confirming = signal<string | null>(null);
  protected readonly rowError = signal('');
  protected readonly generation = signal(0);
  /** The kind picked, as a signal: the handles offered follow it. */
  private readonly kind = signal('');
  protected draft = this.blank();
  protected readonly note = (r: Resolver) => managedNote(r.managedBy);
  protected readonly reloadFn = () => this.reload();
  private readonly pending = new Pending();

  /** The deployment's kinds, and a stored resolver's own when the deployment no longer has it (shown, so the select never hides it). */
  protected readonly kindOptions = computed(() => {
    const listed = (this.kinds.value() ?? []).map(k => ({ kind: k.kind, unlisted: false }));
    const stored = this.editing()?.stored?.kind;
    return stored && !listed.some(k => k.kind === stored) ? [...listed, { kind: stored, unlisted: true }] : listed;
  });
  /** What the kind can handle, and what the stored resolver handles beyond that (to take off). */
  protected readonly handleOptions = computed(() => {
    const offered = this.kinds.value()?.find(k => k.kind === this.kind())?.handles ?? [];
    const stored = this.editing()?.stored?.handles ?? [];
    return [...offered, ...stored.filter(h => !offered.includes(h))];
  });
  protected readonly kindHint = computed(() => KIND_HINTS[this.kind()] ?? '');

  constructor() {
    // Reused for another tenant: what was open or sent for the last one is closed or dropped.
    whenChanged(() => this.tenantId(), () => {
      this.pending.cancel();
      this.busy.set(false);
      this.close();
    });
  }

  private blank() {
    return { key: '', kind: '', handles: [] as string[], settings: '{}', secretRef: '', enabled: true };
  }

  private close(): void {
    this.editing.set(null);
    this.confirming.set(null);
    this.errors.clear();
    this.rowError.set('');
    this.draft = this.blank();
    this.kind.set('');
  }

  protected installed(kind: string): boolean {
    return (this.kinds.value() ?? []).some(k => k.kind === kind);
  }

  protected reload(): void {
    this.close();
    this.resolvers.reload();
    this.kinds.reload();
  }

  protected edit(r: Resolver | null): void {
    this.draft = r ? { key: r.key, kind: r.kind, handles: [...r.handles], settings: JSON.stringify(r.settings ?? {}, null, 2), secretRef: r.secretRef ?? '',
      enabled: r.enabled } : this.blank();
    this.kind.set(this.draft.kind);
    this.errors.clear();
    this.rowError.set('');
    this.editing.set({ isNew: !r, stored: r });
    this.generation.update(g => g + 1);
  }

  /** A new resolver of another kind handles everything that kind can, and starts from its settings, unless some were typed. */
  protected kindChanged(): void {
    this.kind.set(this.draft.kind);
    this.draft.handles = [...(this.kinds.value()?.find(k => k.kind === this.draft.kind)?.handles ?? [])];
    const typed = this.draft.settings.trim();
    const isExample = typed === '' || Object.values(RESOLVER_SETTINGS).some(e => JSON.stringify(e, null, 2) === typed);
    if (isExample) this.draft.settings = JSON.stringify(RESOLVER_SETTINGS[this.draft.kind] ?? {}, null, 2);
  }

  protected toggle(handle: string, on: boolean): void {
    this.draft.handles = on ? [...this.draft.handles.filter(h => h !== handle), handle] : this.draft.handles.filter(h => h !== handle);
  }

  protected save(): void {
    const e = this.editing();
    const key = this.draft.key.trim();
    const isNew = !!e?.isNew;
    let settings: unknown;
    // Left out (null), the stored reference stays: an emptied field would look removed and not be.
    const secretRef = this.draft.secretRef.trim();
    const issues = validateAll([
      // Sent empty, the PUT would go to the resolvers collection, which takes none.
      () => isNew ? keyIssue(key, 'resolver') : null,
      // A PUT creates or replaces: a new resolver is checked against the list, which must have been read.
      () => isNew && key && !this.resolvers.hasValue()
        ? { pointer: '/key', message: "Key: the resolvers couldn't be read, so this key can't be checked as new; refresh first." } : null,
      () => isNew && key && this.resolvers.value()?.some(r => r.key === key)
        ? { pointer: '/key', message: 'Key: there is a resolver with this key already; edit it instead.' } : null,
      () => this.draft.kind ? null : { pointer: '/kind', message: 'Kind: pick what kind of resolver it is.' },
      () => this.draft.handles.length ? null : { pointer: '/handles', message: 'Handles: a resolver handles at least one recipient kind.' },
      () => {
        try {
          settings = this.draft.settings.trim() ? JSON.parse(this.draft.settings) : {};
        } catch (err) {
          return { pointer: '/settings', message: `Settings: not JSON (${(err as Error).message}).` };
        }
        // The API takes an object only; a null would read as "left out" and keep the stored settings without a word.
        return typeof settings !== 'object' || settings === null || Array.isArray(settings)
          ? { pointer: '/settings', message: 'Settings: a JSON object, { "name": value, … }.' } : null;
      },
      () => !secretRef && e?.stored?.secretRef
        ? { pointer: '/secretRef', message: 'Secret reference: can be changed but not removed, the stored one stays. Point it at another, or create a resolver without one.' } : null,
    ]);
    if (issues.length) {
      this.errors.localAll(issues);
      return;
    }
    // In the order the kind lists them, as the API stores them.
    const handles = this.handleOptions().filter(h => this.draft.handles.includes(h));
    this.pending.track(submit(this.api.putResolver(this.tenantId(), key, { kind: this.draft.kind, handles, settings, secretRef: secretRef || null, enabled: this.draft.enabled }),
      this.busy, this.errors, () => this.reload()));
  }

  protected delete(key: string): void {
    this.pending.track(rowAction(this.api.deleteResolver(this.tenantId(), key),
      { busy: this.busy, error: this.rowError, disarm: () => this.confirming.set(null), done: () => this.reload() }));
  }
}
