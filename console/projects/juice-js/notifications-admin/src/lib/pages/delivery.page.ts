import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { RouterLink } from '@angular/router';
import { AccessService, hasPage } from '../core/access.service';
import { NotificationsAdminApi } from '../core/api.service';
import { apiResource } from '../shared/resource';
import { Badge, DisabledInteractive, LoadError, NaTableScroll, NeedsRole, TenantLinkPipe, problemText, words } from '../shared/ui';
import { PageHeader } from '@juice-js/layout';
import { tenantRights } from '../shared/rights';

/**
 * One delivery (phase-4c-plan §4): where it went and through what, the recipients it carries, every attempt with its outcome, and, when
 * it failed, "Retry": the same delivery (its id and content), sent again with a fresh attempt budget (design D6).
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DisabledInteractive, NeedsRole, NaTableScroll, PageHeader, LoadError, DatePipe, RouterLink, MatButtonModule, MatProgressBarModule, Badge, TenantLinkPipe],
  template: `
    <jc-page-header class="na-title-mono" [title]="id()" [crumbs]="[{ label: 'Deliveries', link: (['deliveries'] | naTenant: tenantId()) }]"
      data-testid="delivery-id">
      <button mat-stroked-button type="button" (click)="detail.reload()">Refresh</button>
    </jc-page-header>
    @if (detail.isLoading()) { <mat-progress-bar mode="indeterminate" /> }
    @if (detail.error()) { <na-load-error data-testid="delivery-error" [message]="error()" (retry)="detail.reload()" /> }
    @if (detail.value(); as d) {
      <section class="na-card">
        <div class="na-actions">
          <na-badge [state]="d.delivery.status" data-testid="delivery-status" />
          @if (d.delivery.failureCategory) { <span class="na-muted">{{ label(d.delivery.failureCategory) }}</span> }
          <span class="na-spacer"></span>
          @if (d.delivery.status === 'failed') {
            <button mat-flat-button type="button" (click)="retry()" [disabled]="!can.operate() || retrying()" disabledInteractive
              aria-describedby="retry-needs-role" data-testid="retry">Retry</button>
            <na-needs-role id="retry-needs-role" class="na-muted na-small" [allowed]="can.operate()" role="operator" />
          }
          @if (retried(); as r) { <span data-testid="retry-result">Sent again: {{ label(r.status) }}, retry {{ r.replays }}.</span> }
          @if (retryError()) { <span class="na-error" data-testid="retry-error">{{ retryError() }}</span> }
        </div>
        <table class="na-kv"><tbody>
          <tr><th>Notification</th><td>
            @if (d.delivery.requestId; as request) {
              <a class="na-mono" [routerLink]="['notifications', request] | naTenant: tenantId()" data-testid="delivery-notification">{{ request }}</a>
            } @else { <span class="na-muted">A digest of several</span> }</td></tr>
          <tr><th>Type</th><td>{{ d.delivery.type ?? '—' }}</td></tr>
          <tr><th>Channel</th><td>{{ d.delivery.integration }} <span class="na-muted">({{ d.delivery.channel }})</span>@if (d.delivery.failovers) { <span class="na-muted"> (after {{ d.delivery.failovers }} failover{{ d.delivery.failovers > 1 ? 's' : '' }})</span> }</td></tr>
          <tr><th>Destination</th><td data-testid="delivery-destination">@if (destination(); as to) {
            @if (to.subscriber) { Subscriber @if (hasSubscribers()) { <a [routerLink]="['subscribers', to.subscriber] | naTenant: tenantId()">{{ subscriber.value()?.name || to.subscriber }}</a> } @else {<span>{{ to.subscriber }}</span>}'s inbox }
            @else { {{ to.text }} } }</td></tr>
          <tr><th>Template</th><td>version {{ d.templateVersion }}, {{ d.locale }}</td></tr>
          <tr><th>Created</th><td>{{ d.delivery.createdAt | date: 'MMM d, y, HH:mm:ss' }}</td></tr>
          <tr><th>Completed</th><td>{{ (d.delivery.completedAt | date: 'MMM d, y, HH:mm:ss') ?? '—' }}</td></tr>
          @if (d.providerMessageId) { <tr><th>Provider's id</th><td class="na-mono">{{ d.providerMessageId }}</td></tr> }
        </tbody></table>
      </section>
      <section class="na-card">
        <h2>Attempts</h2>
        <div class="na-table-scroll" naTableScroll="Attempts"><table class="na-table" data-testid="attempts">
          <thead><tr><th>#</th><th>At</th><th>Outcome</th><th>Channel</th><th>Status</th><th>Took</th><th>Error</th></tr></thead>
          <tbody>
            @for (a of d.attempts; track a.number) {
              <tr data-testid="attempt">
                <td>{{ a.number }}</td>
                <td class="na-nowrap">{{ a.at | date: 'MMM d, HH:mm:ss' }}</td>
                <td><na-badge [state]="a.outcome === 'delivered' || a.outcome === 'accepted' ? a.outcome : 'failed'" />
                  <div class="na-muted na-small">{{ label(a.outcome) }}</div></td>
                <td>{{ a.integration }}</td>
                <td>{{ a.statusCode ?? '—' }}</td>
                <td>{{ a.durationMs }} ms</td>
                <td class="na-small">{{ a.error }}</td>
              </tr>
            } @empty { <tr><td colspan="7" class="na-muted">Not attempted yet.</td></tr> }
          </tbody>
        </table></div>
      </section>
      <section class="na-card">
        <h2>Recipients carried</h2>
        <div class="na-table-scroll" naTableScroll="Items"><table class="na-table" data-testid="items">
          <thead><tr><th>Kind</th><th>Named as</th><th>Route</th><th>Resolver</th></tr></thead>
          <tbody>
            @for (i of d.items; track i.recipientId) {
              <tr><td>{{ label(i.kind) }}</td><td class="na-mono">{{ i.namedAs }}</td><td>{{ i.route ?? '—' }}</td><td>{{ i.resolver }}</td></tr>
            }
          </tbody>
        </table></div>
      </section>
    }`,
})
export class DeliveryPage {
  private readonly api = inject(NotificationsAdminApi);
  readonly tenantId = input.required<string>();
  /** The user's rights here: controls they may not use are hidden (the API refuses them anyway). */
  protected readonly can = tenantRights(() => this.tenantId());
  readonly id = input.required<string>();

  protected readonly label = words;
  protected readonly detail = apiResource({ params: () => ({ tenantId: this.tenantId(), id: this.id() }),
    stream: ({ params }) => this.api.delivery(params.tenantId, params.id) });
  protected readonly error = computed(() => problemText(this.detail.error()));
  /** Where it went, from the snapshot the planner kept (a subscriber's inbox, a target, an address, a device or a contact point); as stored when unknown. */
  protected readonly destination = computed((): { subscriber?: string; text?: string } | null => {
    const raw = this.detail.value()?.destinationSnapshot;
    if (!raw) return null;
    let s: Record<string, string | null>;
    try { s = JSON.parse(raw); } catch { return { text: raw }; }
    if (s['subscriber']) return { subscriber: s['subscriber'] };
    if (s['target']) return { text: `Target ${s['target']}: ${s['address'] ?? `${s['addressRef']} (a reference)`}` };
    if (s['address']) return { text: s['address'] };
    if (s['device']) return { text: `Device ${s['device']} (${[s['platform'], s['app']].filter(Boolean).join(', ')})` };
    if (s['contactPoint']) return { text: `Contact point ${s['masked'] ?? s['contactPoint']}` };
    return { text: raw };
  });
  // The inbox's subscriber, for its name (a failed read leaves the id). Only where the deployment has the Subscribers page: an embedded
  // host has no such page or route, so the id stays as text.
  private readonly access = toSignal(inject(AccessService).load());
  protected readonly hasSubscribers = computed(() => { const a = this.access(); return !!a && hasPage(a, 'subscribers'); });
  protected readonly subscriber = apiResource({
    params: () => { const id = this.destination()?.subscriber; return id && this.hasSubscribers() ? { tenantId: this.tenantId(), id } : undefined; },
    stream: ({ params }) => this.api.subscriber(params.tenantId, params.id) });
  protected readonly retrying = signal(false);
  protected readonly retried = signal<{ status: string; replays: number } | null>(null);
  protected readonly retryError = signal('');

  protected retry(): void {
    this.retrying.set(true);
    this.retryError.set('');
    this.api.retry(this.tenantId(), this.id()).subscribe({
      next: r => { this.retrying.set(false); this.retried.set(r); this.detail.reload(); },
      error: e => { this.retrying.set(false); this.retryError.set(problemText(e)); },
    });
  }
}
