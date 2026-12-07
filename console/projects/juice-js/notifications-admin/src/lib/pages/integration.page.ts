import { DatePipe, JsonPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Router, RouterLink } from '@angular/router';
import { map } from 'rxjs';
import { NotificationsAdminApi } from '../core/api.service';
import { Integration, Target } from '../core/models';
import { NOTIFICATIONS_ADMIN_OPTIONS, under } from '../core/options';
import { FormErrors, FormErrorsComponent, KIND_HINTS, NaFieldError, SECRET_REF_HINT, firstField, focuser, keyIssue, kindName, managedNote, rowAction, submit, validateAll, whenChanged } from '../shared/forms';
import { apiResource } from '../shared/resource';
import { Badge, LoadError, NaTableScroll, DisabledInteractive, NeedsRole, TenantLinkPipe, problemText } from '../shared/ui';
import { PageHeader } from '@juice-js/layout';
import { tenantRights } from '../shared/rights';
import { ChannelState, IntegrationForm } from './integration-form';

/**
 * One integration (phase-4c-plan §4): its settings, secret reference and priority, edited in place; its targets (the shared destinations
 * routes name), each by address or by a reference to a secret one; a provider told where its callbacks go when it is one that asks. Rows
 * from the deployment's configuration and the inbox (the service's own) are shown, not edited.
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [NaTableScroll, PageHeader, LoadError, DatePipe, JsonPipe, FormsModule,MatButtonModule, MatCheckboxModule, MatFormFieldModule, MatInputModule, MatProgressBarModule, Badge,
    DisabledInteractive, NeedsRole, TenantLinkPipe, NaFieldError, FormErrorsComponent, IntegrationForm, RouterLink],
  template: `
    <jc-page-header [title]="key()" [crumbs]="[{ label: 'Delivery channels', link: (['integrations'] | naTenant: tenantId()) }]"
      data-testid="integration-title">
      <button mat-stroked-button type="button" (click)="reload()">Refresh</button>
    </jc-page-header>
    @if (integration.isLoading()) { <mat-progress-bar mode="indeterminate" /> }
    @if (integration.error() || providers.error()) { <na-load-error data-testid="integration-error" [message]="error()" (retry)="reload()" /> }
    @if (loaded() && !integration.value()) { <p class="na-muted" data-testid="integration-missing">There is no channel {{ key() }} in this {{ embedded ? 'workspace' : 'tenant' }}.</p> }
    @if (integration.value(); as i) {
      <section class="na-card">
        <div class="na-actions"><na-badge [state]="i.enabled ? 'enabled' : 'disabled'" data-testid="integration-state" />
          <span>{{ kindName(i.channel, i.kind) }} · priority {{ i.priority }}</span>
          <span class="na-muted na-small">updated {{ i.updatedAt | date: 'MMM d, y, HH:mm' }}</span></div>
        <!-- Managed elsewhere, or the user may not configure (#17 review): what it holds, read-only, with nothing to submit. -->
        @if (managed() || !can.configure()) {
          @if (managed()) { <p class="na-notice" data-testid="integration-managed">{{ managed() }}</p> }
          <table class="na-kv" data-testid="integration-read-only"><tbody>
            <tr><th>Settings</th><td><pre class="na-mono">{{ i.settings | json }}</pre></td></tr>
            <tr><th>Secret reference</th><td class="na-mono">{{ i.secretRef ?? '—' }}</td></tr>
          </tbody></table>
        } @else if (providers.value(); as available) {
          <na-integration-form [tenantId]="tenantId()" [providers]="available" [existing]="i" [reloadFn]="reloadFn" (saved)="reload()" />
        }
        <!-- An admin's actions come with the form, once the providers load; a non-admin sees them disabled beside the read-only view. -->
        @if (!managed() && (providers.value() || !can.configure())) {
          <div class="na-actions">
            @if (provider()?.registersCallbacks) {
              <button mat-stroked-button type="button" (click)="registerCallbacks()" [disabled]="busy() || !can.configure()"
                disabledInteractive aria-describedby="integration-needs-role" data-testid="integration-callbacks">Register callbacks</button>
            }
            @if (!confirmingDelete()) {
              <button mat-button type="button" (click)="armDelete()" [disabled]="!can.configure() || inUse()"
                disabledInteractive [attr.aria-describedby]="inUse() ? 'integration-in-use' : 'integration-needs-role'" data-testid="integration-delete">Delete…</button>
            } @else {
              <span class="na-confirm">Delete {{ i.key }}@if (i.targets.length; as n) { and its {{ n }} target{{ n === 1 ? '' : 's' }}}?
                <button mat-flat-button type="button" (click)="delete()" [disabled]="busy()" data-testid="integration-delete-confirm">Delete</button>
                <button mat-button type="button" (click)="keep()" data-testid="integration-delete-keep">Keep it</button></span>
            }
            <na-needs-role id="integration-needs-role" class="na-muted na-small" [allowed]="can.configure()" />
            @if (inUse() && can.configure()) {
              <span id="integration-in-use" class="na-muted na-small" data-testid="integration-in-use">Deliveries went through this channel, so it stays
                for their history: untick Enabled and save to stop it.</span>
            }
          </div>
          @if (actionText()) { <p data-testid="integration-action-result">{{ actionText() }}</p> }
          @if (actionError()) { <p class="na-error" data-testid="integration-action-error">{{ actionError() }}</p> }
        }
      </section>

      @if (i.managedBy !== 'service') {
        <section class="na-card">
          <div class="na-head"><h2>Targets</h2><span class="na-spacer"></span>
            @if (!managed() && !editing()) { <button mat-stroked-button type="button" (click)="edit(null)" [disabled]="!can.configure()"
              disabledInteractive aria-describedby="integration-needs-role" data-testid="target-new">Add a target</button> }</div>
          @if (routeTarget(); as t) {
            <p class="na-notice" data-testid="channel-ready">{{ ready === key() ? 'Channel ready.' : 'No route sends to this channel yet.' }}
              <a mat-flat-button [routerLink]="['routes'] | naTenant: tenantId()" [queryParams]="{ target: t }" data-testid="route-alerts">Route alerts to it</a></p>
          }
          <p class="na-hint">Where this channel delivers. Routes send to these. {{ targetHint() }}</p>
          @if (editing(); as e) {
            <form class="na-form na-card" (ngSubmit)="saveTarget()" data-testid="target-form">
              <div class="na-form-grid">
                <mat-form-field subscriptSizing="dynamic" class="na-field-md"><mat-label>Key</mat-label>
                  <input matInput name="targetKey" [(ngModel)]="target.key" [disabled]="!e.isNew" required data-testid="target-key"
                    [naError]="targetErrors" naPointer="/key">
                  @for (m of targetErrors.of('/key'); track $index) { <mat-error data-testid="field-error" [attr.data-pointer]="m.pointer">{{ m.message }}</mat-error> }
                </mat-form-field>
                <mat-form-field subscriptSizing="dynamic" class="na-field-lg"><mat-label>Address</mat-label>
                  <input matInput name="address" [(ngModel)]="target.address" spellcheck="false" data-testid="target-address"
                    [naError]="targetErrors" naPointer="/address">
                  @for (m of targetErrors.of('/address'); track $index) { <mat-error data-testid="field-error" [attr.data-pointer]="m.pointer">{{ m.message }}</mat-error> }
                </mat-form-field>
                <mat-checkbox name="targetEnabled" [(ngModel)]="target.enabled" data-testid="target-enabled">Enabled</mat-checkbox>
              </div>
              <div class="na-form-grid">
                <mat-form-field subscriptSizing="dynamic" class="na-field-full"><mat-label>Or an address reference</mat-label>
                  <input matInput name="addressRef" [(ngModel)]="target.addressRef" autocomplete="off" spellcheck="false" data-testid="target-address-ref"
                    [naError]="targetErrors" naPointer="/addressRef">
                  <mat-hint>For an address that is itself a secret (a webhook URL with a token in it). {{ secretRefHint }}</mat-hint>
                  @for (m of targetErrors.of('/addressRef'); track $index) { <mat-error data-testid="field-error" [attr.data-pointer]="m.pointer">{{ m.message }}</mat-error> }
                </mat-form-field>
              </div>
              <na-form-errors [errors]="targetErrors" [shown]="['/key', '/address', '/addressRef']" [reload]="reloadFn" />
              <div class="na-actions">
                <button mat-flat-button type="submit" [disabled]="busy()" data-testid="target-save">{{ e.isNew ? 'Add' : 'Save' }}</button>
                <button mat-button type="button" (click)="closeTarget()">Cancel</button>
              </div>
            </form>
          }
          <div class="na-table-scroll" naTableScroll="Targets"><table class="na-table" data-testid="targets">
            <thead><tr><th>Target</th><th>Address</th><th>State</th><th>Updated</th><th><span class="jc-sr-only">Actions</span></th></tr></thead>
            <tbody>
              @for (t of i.targets; track t.key) {
                <tr data-testid="target-row" [attr.data-key]="t.key" [class.na-off]="!t.enabled">
                  <td>{{ t.key }}@if (t.managedBy === 'config') { <div class="na-muted na-small">from configuration</div> }</td>
                  <td class="na-mono">@if (t.addressRef) { <span title="A reference: the address is a secret">{{ t.addressRef }}</span> } @else { {{ t.address }} }</td>
                  <td><na-badge [state]="t.enabled ? 'enabled' : 'disabled'" /></td>
                  <td class="na-nowrap">{{ t.updatedAt | date: 'MMM d, HH:mm' }}</td>
                  <td class="na-nowrap">
                    @if (!managed() && t.managedBy === 'api') {
                      <button mat-button type="button" (click)="edit(t)" [disabled]="!can.configure()"
                        disabledInteractive aria-describedby="integration-needs-role" data-testid="target-edit">Edit</button>
                      @if (confirmingTarget() === t.key) {
                        <button mat-flat-button type="button" (click)="deleteTarget(t.key)" [disabled]="busy()" data-testid="target-delete-confirm">Delete</button>
                        <button mat-button type="button" (click)="keepTarget(t.key)" data-testid="target-delete-keep">Keep</button>
                      } @else {
                        <button mat-button type="button" (click)="armTarget(t.key)" [disabled]="!can.configure()"
                          disabledInteractive aria-describedby="integration-needs-role" data-testid="target-delete">Delete…</button>
                      }
                    }
                  </td>
                </tr>
              } @empty { <tr><td colspan="5" class="na-muted">No targets.</td></tr> }
            </tbody>
          </table></div>
          @if (targetError()) { <p class="na-error" data-testid="target-error">{{ targetError() }}</p> }
        </section>
      }
    }`,
})
export class IntegrationPage {
  private readonly api = inject(NotificationsAdminApi);
  private readonly router = inject(Router);
  private readonly base = inject(NOTIFICATIONS_ADMIN_OPTIONS).basePath;
  readonly tenantId = input.required<string>();
  /** The user's rights here: controls they may not use are hidden (the API refuses them anyway). */
  protected readonly can = tenantRights(() => this.tenantId());
  protected readonly embedded = inject(NOTIFICATIONS_ADMIN_OPTIONS).embedded;
  readonly key = input.required<string>();

  // The API has no read of one integration: the tenant's list, and this one in it (null when it isn't there).
  protected readonly integration = apiResource({ params: () => ({ tenantId: this.tenantId(), key: this.key() }),
    stream: ({ params }) => this.api.integrations(params.tenantId).pipe(map(list => list.find(i => i.key === params.key) ?? null)) });
  protected readonly providers = apiResource({ params: () => this.tenantId(), stream: ({ params }) => this.api.providers(params) });
  // The API refuses to delete a channel any delivery went through (integration_in_use): one delivery of it, any time, says so first.
  private readonly delivered = apiResource({ params: () => ({ tenantId: this.tenantId(), key: this.key() }),
    stream: ({ params }) => this.api.deliveries(params.tenantId, { integration: params.key }, null, 1).pipe(map(p => p.items.length > 0)) });
  protected readonly inUse = computed(() => !!this.delivered.value());
  private readonly routes = apiResource({ params: () => this.tenantId(), stream: ({ params }) => this.api.routes(params) });
  /** The target "Route alerts to it" offers: the new channel's first, or one of a channel no route sends to yet. */
  protected readonly routeTarget = computed(() => {
    const i = this.integration.value();
    if (!i || this.managed() || !this.can.configure()) return null;
    if (this.ready === i.key) return this.ready;
    const named = new Set((this.routes.value() ?? []).flatMap(r => r.targets));
    return this.routes.hasValue() && !i.targets.some(t => named.has(t.key)) ? i.targets.find(t => t.enabled)?.key ?? null : null;
  });
  protected readonly kindName = kindName;
  protected readonly loaded = computed(() => this.integration.hasValue() && !this.integration.isLoading());
  protected readonly provider = computed(() => {
    const i = this.integration.value();
    return i ? this.providers.value()?.find(p => p.channel === i.channel && p.kind === i.kind) ?? null : null;
  });
  protected readonly managed = computed(() => managedNote(this.integration.value()?.managedBy));
  protected readonly targetHint = computed(() => KIND_HINTS[this.integration.value()?.kind ?? '']?.target ?? '');
  protected readonly error = computed(() => problemText(this.integration.error() ?? this.providers.error()));
  protected readonly secretRefHint = SECRET_REF_HINT;
  protected readonly reloadFn = () => this.reload();

  protected readonly busy = signal(false);
  protected readonly confirmingDelete = signal(false);
  protected readonly actionText = signal('');
  protected readonly actionError = signal('');

  protected readonly editing = signal<{ isNew: boolean } | null>(null);
  private readonly focusOn = focuser();
  /** The key of the target whose Edit opened the form (null: Add a target). */
  private opener: string | null = null;
  protected target = { key: '', address: '', addressRef: '', enabled: true };
  protected readonly targetErrors = new FormErrors();
  protected readonly confirmingTarget = signal<string | null>(null);
  protected readonly targetError = signal('');

  // What the page that made this channel said (the router's state, read as the page is made): its first target's key, or the refused one.
  // None when the page is opened any other way.
  private readonly handoff = inject(Router).getCurrentNavigation()?.extras.state as ChannelState | undefined;
  protected readonly ready = this.handoff?.routeTo;
  private pending = this.handoff?.pendingTarget;

  constructor() {
    // Reused for another integration (or tenant): a target form or a confirmation armed for the last one is closed.
    whenChanged(() => [this.tenantId(), this.key()], () => {
      this.close();
      this.actionText.set('');
      this.actionError.set('');
    });
    // The first target the channel's form couldn't add: opened once the channel is read, as typed, with the API's answer on its field.
    effect(() => {
      if (!this.pending || !this.integration.value()) return;
      const { problem, ...target } = this.pending;
      this.pending = undefined;
      // Back, Forward and a reload replay a page's history state: the refused target is shown once.
      history.replaceState({ ...history.state, pendingTarget: undefined }, '');
      untracked(() => {
        this.edit(null);
        this.target = { ...target, address: target.address ?? '', addressRef: target.addressRef ?? '', enabled: true };
        this.targetErrors.set(problem);
      });
    });
    // Just made (and no refused target to show): focus goes to "Route alerts to it", or Add a target, once the channel is read.
    if (this.handoff && !this.pending) {
      const once = effect(() => {
        if (!this.integration.value()) return;
        once.destroy();
        this.focusOn('[data-testid="route-alerts"]', '[data-testid="target-new"]');
      });
    }
  }

  private close(): void {
    this.editing.set(null);
    this.confirmingDelete.set(false);
    this.confirmingTarget.set(null);
    this.targetErrors.clear();
    this.targetError.set('');
  }

  protected reload(): void {
    this.close();
    this.integration.reload();
    this.delivered.reload();
    this.routes.reload();
    // The form needs the providers: a read that failed is asked again.
    if (this.providers.error()) this.providers.reload();
  }

  protected registerCallbacks(): void {
    this.actionText.set('');
    rowAction(this.api.registerCallbacks(this.tenantId(), this.key()), { busy: this.busy, error: this.actionError, disarm: () => undefined,
      done: () => this.actionText.set('The provider now sends its callbacks here.') });
  }

  protected armDelete(): void {
    this.confirmingDelete.set(true);
    this.focusOn('[data-testid="integration-delete-keep"]');
  }

  /** The confirmation is closed, and focus goes back to the Delete… that opened it. */
  protected keep(): void {
    this.confirmingDelete.set(false);
    this.focusOn('[data-testid="integration-delete"]');
  }

  protected delete(): void {
    this.actionText.set('');
    rowAction(this.api.deleteIntegration(this.tenantId(), this.key()), { busy: this.busy, error: this.actionError, disarm: () => this.keep(),
      done: () => void this.router.navigate([under(this.base, `tenants/${this.tenantId()}`), 'integrations']) });
  }

  protected edit(t: Target | null): void {
    this.target = t ? { key: t.key, address: t.address ?? '', addressRef: t.addressRef ?? '', enabled: t.enabled }
      : { key: '', address: '', addressRef: '', enabled: true };
    this.targetErrors.clear();
    this.opener = t?.key ?? null;
    this.editing.set({ isNew: !t });
    this.focusOn(firstField('[data-testid="target-form"]'));
  }

  /** The form is closed, and focus goes back to the Edit of the target that opened it, or Add a target when that target is gone. */
  protected closeTarget(): void {
    this.editing.set(null);
    this.focusOn(this.opener && `[data-key="${this.opener}"] [data-testid="target-edit"]`, '[data-testid="target-new"]');
  }

  protected saveTarget(): void {
    const key = this.target.key.trim();
    const isNew = this.editing()?.isNew;
    const address = this.target.address.trim();
    const addressRef = this.target.addressRef.trim();
    const kind = this.integration.value()?.kind;
    const issues = validateAll([
      // Sent empty, the PUT would go to the targets collection, which takes none.
      () => isNew ? keyIssue(key, 'target') : null,
      () => isNew && key && this.integration.value()?.targets.some(t => t.key === key)
        ? { pointer: '/key', message: 'Key: this channel has a target with this key already; edit it instead.' } : null,
      // Neither sent keeps the stored address (the API's PUT keeps what isn't named): both emptied, the save would change nothing there.
      () => !address && !addressRef
        ? { pointer: '/address', message: isNew ? 'Address: give an address, or an address reference.'
          : 'Address: a target keeps an address; give one, or an address reference, to replace it.' } : null,
      () => kind === 'webhook' && address && !/^https?:\/\/\S+$/i.test(address)
        ? { pointer: '/address', message: 'Address: a webhook target is an http(s) URL, without spaces.' } : null,
    ]);
    if (issues.length) {
      this.targetErrors.localAll(issues);
      return;
    }
    submit(this.api.putTarget(this.tenantId(), this.key(), key, { address: address || null, addressRef: addressRef || null, enabled: this.target.enabled }),
      this.busy, this.targetErrors, () => { this.reload(); this.closeTarget(); });
  }

  protected armTarget(key: string): void {
    this.confirmingTarget.set(key);
    this.focusOn(`[data-key="${key}"] [data-testid="target-delete-keep"]`);
  }

  protected keepTarget(key: string): void {
    this.confirmingTarget.set(null);
    this.focusOn(`[data-key="${key}"] [data-testid="target-delete"]`);
  }

  /** Deleted, focus goes to Add a target (the row is gone); refused, back to the row's Delete…. */
  protected deleteTarget(key: string): void {
    rowAction(this.api.deleteTarget(this.tenantId(), this.key(), key), { busy: this.busy, error: this.targetError, disarm: () => this.keepTarget(key),
      done: () => { this.reload(); this.focusOn('[data-testid="target-new"]'); } });
  }
}
