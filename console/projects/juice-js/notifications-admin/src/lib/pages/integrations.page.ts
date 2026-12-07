import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Router, RouterLink } from '@angular/router';
import { NotificationsAdminApi } from '../core/api.service';
import { NOTIFICATIONS_ADMIN_OPTIONS, under } from '../core/options';
import { firstField, focuser, kindName, whenChanged } from '../shared/forms';
import { apiResource } from '../shared/resource';
import { Badge, LoadError, NaTableScroll, DisabledInteractive, NeedsRole, TenantLinkPipe, problemText } from '../shared/ui';
import { PageHeader } from '@juice-js/layout';
import { tenantRights } from '../shared/rights';
import { IntegrationForm, SavedChannel } from './integration-form';

/**
 * The tenant's integrations (phase-4c-plan §4): each provider connection by channel, in failover order, with its targets. A new one is
 * created here and opened to add its targets.
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [NaTableScroll, PageHeader, DatePipe, RouterLink, MatButtonModule, LoadError,MatProgressBarModule, DisabledInteractive, NeedsRole, Badge, TenantLinkPipe, IntegrationForm],
  template: `
    <jc-page-header title="Delivery channels">
      @if (!creating()) { <button mat-flat-button type="button" (click)="open()" [disabled]="!providers.value() || !integrations.hasValue() || !can.configure()"
        disabledInteractive aria-describedby="integrations-needs-role" data-testid="integration-new">New channel</button> }
      <button mat-stroked-button type="button" (click)="refresh()" data-testid="refresh">Refresh</button></jc-page-header>
    <na-needs-role id="integrations-needs-role" class="na-muted na-small" [allowed]="can.configure()" />
    <!-- Only with the list read: a PUT creates or replaces, so a new key is checked against the tenant's. -->
    @if (creating() && integrations.hasValue() && providers.value(); as available) {
      <section class="na-card"><h2>New channel</h2>
        <na-integration-form [tenantId]="tenantId()" [providers]="available" [takenKeys]="keys()" (saved)="created($event)" (cancelled)="cancel()" />
      </section>
    }
    @if (integrations.isLoading()) { <mat-progress-bar mode="indeterminate" /> }
    @if (integrations.error() || providers.error()) { <na-load-error data-testid="integrations-error" [message]="error()" (retry)="refresh()" /> }
    <div class="na-table-scroll" naTableScroll="Channels"><table class="na-table" data-testid="integrations">
      <thead><tr><th>Channel</th><th>Kind</th><th>Priority</th><th>State</th><th>Targets</th><th>Secret reference</th><th>Updated</th></tr></thead>
      <tbody>
        @for (i of sorted(); track i.key) {
          <tr data-testid="integration-row" [attr.data-key]="i.key" [class.na-off]="!i.enabled">
            <td class="na-nowrap"><a [routerLink]="['integrations', i.key] | naTenant: tenantId()">{{ i.key }}</a>
              @if (i.managedBy !== 'api') { <div class="na-muted na-small">{{ i.managedBy === 'config' ? 'from configuration' : "the service's own" }}</div> }</td>
            <td>{{ kindName(i.channel, i.kind) }}</td><td>{{ i.priority }}</td>
            <td><na-badge [state]="i.enabled ? 'enabled' : 'disabled'" /></td>
            <td>{{ i.targets.length }}</td>
            <td class="na-mono na-nowrap">{{ i.secretRef ?? '—' }}</td>
            <td class="na-nowrap">{{ i.updatedAt | date: 'MMM d, HH:mm' }}</td>
          </tr>
        } @empty { @if (!integrations.isLoading() && !integrations.error()) { <tr><td colspan="7" class="na-muted">No channels yet.</td></tr> } }
      </tbody>
    </table></div>`,
})
export class IntegrationsPage {
  private readonly api = inject(NotificationsAdminApi);
  private readonly router = inject(Router);
  private readonly base = inject(NOTIFICATIONS_ADMIN_OPTIONS).basePath;
  readonly tenantId = input.required<string>();
  /** The user's rights here: controls they may not use are hidden (the API refuses them anyway). */
  protected readonly can = tenantRights(() => this.tenantId());

  protected readonly integrations = apiResource({ params: () => this.tenantId(), stream: ({ params }) => this.api.integrations(params) });
  protected readonly providers = apiResource({ params: () => this.tenantId(), stream: ({ params }) => this.api.providers(params) });
  protected readonly creating = signal(false);
  protected readonly kindName = kindName;
  private readonly focusOn = focuser();
  protected readonly keys = computed(() => (this.integrations.value() ?? []).map(i => i.key));
  /** By channel, then in the order the dispatcher tries them. */
  protected readonly sorted = computed(() => [...(this.integrations.value() ?? [])]
    .sort((a, b) => a.channel.localeCompare(b.channel) || a.priority - b.priority || a.key.localeCompare(b.key)));
  protected readonly error = computed(() => problemText(this.integrations.error() ?? this.providers.error()));

  constructor() {
    // Reused for another tenant: a form opened for the last one is closed.
    whenChanged(() => this.tenantId(), () => this.creating.set(false));
  }

  protected open(): void {
    this.creating.set(true);
    this.focusOn(firstField('na-integration-form'));
  }

  protected cancel(): void {
    this.creating.set(false);
    this.focusOn('[data-testid="integration-new"]');
  }

  protected refresh(): void {
    this.integrations.reload();
    // New integration needs the providers: a read that failed is asked again.
    if (this.providers.error()) this.providers.reload();
  }

  protected created({ integration, handoff }: SavedChannel): void {
    this.creating.set(false);
    void this.router.navigate([under(this.base, `tenants/${this.tenantId()}`), 'integrations', integration.key], { state: handoff ?? {} });
  }
}
