import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { NotificationsAdminApi } from '../core/api.service';
import { Integration, Provider } from '../core/models';
import { FormErrors, FormErrorsComponent, KIND_HINTS, NaFieldError, SECRET_REF_HINT, SETTINGS_FIELDS, isBlankNumber, keyIssue, kindName, submit, validateAll } from '../shared/forms';

/**
 * A channel's (an integration's) fields (design §9, docs/providers.md): the provider kind, which gives the delivery channel, a new one's
 * key, the provider's settings as fields (JSON for a kind this admin doesn't know), the reference to its secret (I53: never the secret),
 * its priority among the channel's integrations (failover order) and whether it is on, and, for a new one, its first target.
 * An existing one keeps its key and delivery channel; the API refuses a change of either.
 */
@Component({
  selector: 'na-integration-form',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, MatButtonModule, MatCheckboxModule, MatFormFieldModule, MatInputModule, MatSelectModule, NaFieldError,
    FormErrorsComponent],
  template: `
    <form class="na-form" (ngSubmit)="save()" data-testid="integration-form">
      <!-- Made afresh on each fill: ngModel writes nothing to an input whose model value is unchanged, so a field typed over would keep its text. -->
      @for (g of [generation()]; track g) {
      <div class="na-form-grid">
        <mat-form-field subscriptSizing="dynamic" class="na-field-sm"><mat-label>Provider</mat-label>
          <mat-select name="kind" [(ngModel)]="draft.kind" (ngModelChange)="kindChanged()" required data-testid="integration-kind"
            [naError]="errors" naPointer="/kind">
            @for (p of kinds(); track p.kind) {
              <mat-option [value]="p.kind">{{ kindName(p.channel, p.kind) }}@if (p.unlisted) { <span class="na-muted">(not in this deployment)</span> }</mat-option>
            }
          </mat-select>
          @for (e of errors.of('/kind'); track $index) { <mat-error data-testid="field-error" [attr.data-pointer]="e.pointer">{{ e.message }}</mat-error> }
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic" class="na-field-md"><mat-label>Key</mat-label>
          <input matInput name="key" [(ngModel)]="draft.key" [disabled]="!!existing()" required data-testid="integration-key" [naError]="errors" naPointer="/key">
          @for (e of errors.of('/key'); track $index) { <mat-error data-testid="field-error" [attr.data-pointer]="e.pointer">{{ e.message }}</mat-error> }
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic" class="na-field-sm"><mat-label>Priority</mat-label>
          <input matInput type="number" name="priority" [(ngModel)]="draft.priority" min="0" data-testid="integration-priority"
            [naError]="errors" naPointer="/priority">
          <mat-hint>Lower first; the next one takes over on failure.</mat-hint>
          @for (e of errors.of('/priority'); track $index) { <mat-error data-testid="field-error" [attr.data-pointer]="e.pointer">{{ e.message }}</mat-error> }
        </mat-form-field>
        <mat-checkbox name="enabled" [(ngModel)]="draft.enabled" data-testid="integration-enabled">Enabled</mat-checkbox>
      </div>
      <div class="na-form-grid">
        @for (f of fields(); track f.key) {
          <mat-form-field subscriptSizing="dynamic" class="na-field-md"><mat-label>{{ f.label }}</mat-label>
            @if (f.options) {
              <mat-select [name]="'setting-' + f.key" [(ngModel)]="values[f.key]" [attr.data-testid]="'setting-' + f.key" [naError]="errors" [naPointer]="'/settings/' + f.key">
                <mat-option value="">Default</mat-option>
                @for (o of f.options; track o) { <mat-option [value]="o">{{ o }}</mat-option> }
              </mat-select>
            } @else {
              <input matInput [name]="'setting-' + f.key" [(ngModel)]="values[f.key]" spellcheck="false" [attr.data-testid]="'setting-' + f.key"
                [naError]="errors" [naPointer]="'/settings/' + f.key">
            }
            @if (f.hint) { <mat-hint>{{ f.hint }}</mat-hint> }
            @for (e of errors.of('/settings/' + f.key); track $index) { <mat-error data-testid="field-error" [attr.data-pointer]="e.pointer">{{ e.message }}</mat-error> }
          </mat-form-field>
        }
        @if (showJson()) {
        <mat-form-field subscriptSizing="dynamic" class="na-field-full"><mat-label>Settings (JSON)</mat-label>
          <textarea matInput name="settings" [(ngModel)]="draft.settings" rows="6" spellcheck="false" data-testid="integration-settings"
            [naError]="errors" naPointer="/settings"></textarea>
          <mat-hint>The provider's settings, as <a href="https://github.com/PavellisLabs/Juice.Notifications/blob/HEAD/docs/providers.md" target="_blank" rel="noopener">the providers page</a> lists them. No secrets here: the secret reference names where they are.</mat-hint>
          @for (e of errors.of('/settings'); track $index) { <mat-error data-testid="field-error" [attr.data-pointer]="e.pointer">{{ e.message }}</mat-error> }
        </mat-form-field>
        }
        <mat-form-field subscriptSizing="dynamic" class="na-field-full"><mat-label>Secret reference</mat-label>
          <input matInput name="secretRef" [(ngModel)]="draft.secretRef" autocomplete="off" spellcheck="false" placeholder="env:NOTIFICATIONS_SECRET_…"
            [required]="signs()" data-testid="integration-secret-ref" [naError]="errors" naPointer="/secretRef">
          <mat-hint>{{ secretHint() }}</mat-hint>
          @for (e of errors.of('/secretRef'); track $index) { <mat-error data-testid="field-error" [attr.data-pointer]="e.pointer">{{ e.message }}</mat-error> }
        </mat-form-field>
        @if (targetHint(); as hint) {
          <mat-form-field subscriptSizing="dynamic" class="na-field-full"><mat-label>{{ refTarget() ? 'Address reference' : 'Address' }}</mat-label>
            <input matInput name="address" [(ngModel)]="draft.address" autocomplete="off" spellcheck="false" data-testid="integration-address">
            <mat-hint>{{ hint }} Optional here: a target can be added later.</mat-hint>
          </mat-form-field>
        }
      </div>
      <na-form-errors [errors]="errors" [shown]="shown" [reload]="reloadFn()" />
      <div class="na-actions">
        <button mat-flat-button type="submit" [disabled]="busy()" data-testid="integration-save">{{ existing() ? 'Save' : 'Create' }}</button>
        <button mat-button type="button" (click)="cancel()">Cancel</button>
      </div>
      }
    </form>`,
})
export class IntegrationForm {
  private readonly api = inject(NotificationsAdminApi);
  readonly tenantId = input.required<string>();
  readonly providers = input.required<Provider[]>();
  /** The integration edited; null for a new one. */
  readonly existing = input<Integration | null>(null);
  /** The tenant's keys: a new integration can't take one (a PUT to it would change that integration instead). */
  readonly takenKeys = input<string[]>([]);
  /** Reads the integration again (after a conflict). */
  readonly reloadFn = input<(() => void) | null>(null);
  readonly saved = output<SavedChannel>();
  readonly cancelled = output<void>();

  // The API reports every settings error at `/settings`: without the JSON box no field shows it, so it is listed.
  protected readonly shown = (pointer: string) => /^\/(key|kind|priority|secretRef)(\/|$)/.test(pointer) || pointer.startsWith('/settings/') || (this.showJson() && pointer === '/settings');
  protected readonly errors = new FormErrors();
  protected readonly busy = signal(false);
  protected draft = { key: '', kind: '', settings: '{}', secretRef: '', priority: 0, enabled: true, address: '' };
  /** The provider's settings as typed into its fields, by key. */
  protected values: Record<string, string> = {};
  private readonly kind = signal('');
  protected readonly generation = signal(0);

  // An existing integration's kind stays an option though the deployment no longer lists it: an empty select would hide what is stored,
  // and invite picking another provider. Its channel is fixed; a new one takes its provider's.
  protected readonly kinds = computed(() => {
    const i = this.existing();
    const listed: (Provider & { unlisted?: boolean })[] = this.providers().filter(p => !i || p.channel === i.channel);
    return i && !listed.some(p => p.kind === i.kind)
      ? [...listed, { channel: i.channel, kind: i.kind, signs: false, registersCallbacks: false, unlisted: true }] : listed;
  });
  /** The settings fields of the kind chosen: none for a kind without settings, null for one this table lacks or an integration with settings it doesn't list (the JSON box). */
  protected readonly fields = computed(() => {
    const listed = SETTINGS_FIELDS[this.kind()];
    const stored = Object.entries(this.existing()?.settings ?? {});
    return listed && stored.every(([k, v]) => typeof v === 'string' && listed.some(f => f.key === k)) ? listed : null;
  });
  protected readonly showJson = computed(() => !!this.kind() && !this.fields());
  protected readonly targetHint = computed(() => this.existing() ? '' : KIND_HINTS[this.kind()]?.target ?? '');
  protected readonly refTarget = computed(() => !!KIND_HINTS[this.kind()]?.ref);
  protected readonly signs = computed(() => !!this.providers().find(p => p.kind === this.kind())?.signs);
  protected readonly secretHint = computed(() =>
    [this.signs() ? 'Required: this provider signs what it sends.' : '', KIND_HINTS[this.kind()]?.secret ?? '', SECRET_REF_HINT].filter(Boolean).join(' '));
  protected readonly kindName = kindName;

  /**
   * Which version of the integration the fields hold: its key and when it last changed. A page reload that reads the same version (after a
   * target is added, or Refresh) leaves what is being typed alone; a new version (this form's save, or someone else's) fills them afresh.
   */
  private readonly version = computed(() => {
    const i = this.existing();
    return i ? `${i.key}|${i.updatedAt}` : '';
  });

  constructor() {
    effect(() => {
      this.version();
      untracked(() => this.fill());
    });
  }

  /** The fields as the integration was read. */
  private fill(): void {
    const i = this.existing();
    if (i) {
      this.draft = { key: i.key, kind: i.kind, settings: JSON.stringify(i.settings ?? {}, null, 2),
        secretRef: i.secretRef ?? '', priority: i.priority, enabled: i.enabled, address: '' };
      this.values = Object.fromEntries(Object.entries(i.settings ?? {}).filter(([, v]) => typeof v === 'string')) as Record<string, string>;
    }
    this.kind.set(this.draft.kind);
    this.errors.clear();
    this.generation.update(g => g + 1);
  }

  /** Puts back what was read, then lets the page know. */
  protected cancel(): void {
    this.fill();
    this.cancelled.emit();
  }

  /** Another provider: what was typed for the last one's settings doesn't carry over. */
  protected kindChanged(): void {
    this.kind.set(this.draft.kind);
    if (!this.existing()) {
      this.values = {};
      this.draft.settings = '{}';
      this.draft.address = '';
    }
  }

  protected save(): void {
    let settings: unknown = Object.fromEntries(Object.entries(this.values).map(([k, v]) => [k, (v ?? '').trim()]).filter(([, v]) => v));
    const secretRef = this.draft.secretRef.trim();
    const key = this.draft.key.trim();
    const address = this.draft.address.trim();
    const channel = this.existing()?.channel ?? this.providers().find(p => p.kind === this.draft.kind)?.channel;
    const issues = validateAll([
      () => {
        if (!this.showJson()) return null;
        try {
          settings = this.draft.settings.trim() ? JSON.parse(this.draft.settings) : {};
        } catch (e) {
          return { pointer: '/settings', message: `Settings: not JSON (${(e as Error).message}).` };
        }
        // The API takes an object only; a null would read as "left out" and keep the stored settings without a word.
        return typeof settings !== 'object' || settings === null || Array.isArray(settings)
          ? { pointer: '/settings', message: 'Settings: a JSON object, { "name": value, … }.' } : null;
      },
      // A cleared priority reads null, which would be sent as 0: first in the channel's failover order, not what was meant.
      () => isBlankNumber(this.draft.priority) || Number(this.draft.priority) < 0 || !Number.isInteger(Number(this.draft.priority))
        ? { pointer: '/priority', message: 'Priority: a whole number, 0 or more; lower is tried first.' } : null,
      // A secret reference left out keeps the stored one (the API's PUT keeps what isn't sent): emptied, it would stay without a word.
      () => !secretRef && this.existing()?.secretRef
        ? { pointer: '/secretRef', message: 'Secret reference: can be changed but not removed, the stored one stays. Point it at another, or create a channel without one.' } : null,
      () => !secretRef && this.signs() && !this.existing()?.secretRef ? { pointer: '/secretRef', message: 'Secret reference: this provider signs what it sends; name its secret.' } : null,
      () => this.existing() ? null : keyIssue(key, 'channel'),
      () => !this.existing() && key && this.takenKeys().includes(key)
        ? { pointer: '/key', message: 'Key: there is a channel with this key already; open it to change it.' } : null,
      () => channel ? null : { pointer: '/kind', message: 'Provider: choose the provider kind.' },
    ]);
    if (issues.length) {
      this.errors.localAll(issues);
      return;
    }
    submit(this.api.putIntegration(this.tenantId(), key, { channel: channel!, kind: this.draft.kind, settings: settings as Record<string, unknown>,
      secretRef: secretRef || null, priority: Number(this.draft.priority), enabled: this.draft.enabled }), this.busy, this.errors,
      saved => address && !this.existing() ? this.addTarget(saved, address) : this.saved.emit({ integration: saved }));
  }

  /**
   * The first target, named like the channel. One that fails leaves the channel made: the page opens it with the target form filled in and
   * the API's refusal on its field.
   */
  private addTarget(integration: Integration, address: string): void {
    const { key } = integration;
    const body = this.refTarget() ? { address: null, addressRef: address } : { address, addressRef: null };
    this.busy.set(true);
    this.api.putTarget(this.tenantId(), key, key, { ...body, enabled: true }).subscribe({
      next: () => { this.busy.set(false); this.saved.emit({ integration, handoff: { routeTo: key } }); },
      error: e => { this.busy.set(false); this.saved.emit({ integration, handoff: { pendingTarget: { key, ...body, problem: { status: e.status, error: e.error } } } }); },
    });
  }
}

/** What the page opened after a new channel is told through the router's state (never the URL: an address stays out of history and logs). */
export interface ChannelState {
  /** The channel's first target was added: the key to offer a route for. */
  routeTo?: string;
  /** The first target was refused: the form for it, as typed, with the API's answer. */
  pendingTarget?: { key: string; address: string | null; addressRef: string | null; problem: { status: number; error: unknown } };
}

export interface SavedChannel { integration: Integration; handoff?: ChannelState }
