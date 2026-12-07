import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { Router, RouterLink } from '@angular/router';
import { PageHeader } from '@juice-js/layout';
import { firstValueFrom, of, switchMap } from 'rxjs';
import { AccessService, EMPTY_ACCESS } from '../core/access.service';
import { NoAccessReason } from '../core/guards';
import { NOTIFICATIONS_ADMIN_OPTIONS, normalizeBasePath, under } from '../core/options';

const NOT_YOURS = "This link isn't one you can open.";
const NOT_NOW = "Notifications aren't available right now.";
const NOTHING = "Your account can't administer notifications here. Ask an admin for access.";
/** The text per reason in an embedded host; the reasons not here (unavailable, page) name no tenant and keep theirs. */
const EMBEDDED_TEXT: Partial<Record<string, string>> = {
  tenant: NOT_YOURS, unknown: NOT_YOURS, 'platform-only': NOT_YOURS, inactive: NOT_NOW, starting: NOT_NOW, none: NOTHING, platform: NOTHING,
};

/**
 * Where the guards send someone with nothing to open here (phase-4c-plan p4c-d3), saying why: the access couldn't be read; the tenant in a
 * link isn't theirs (or isn't a tenant id); the platform's pages without being a platform admin; or they administer no tenant at all (a platform admin: no tenant has a linked application yet).
 * "Try again" reads the access afresh and goes back to the link they opened. The Console is for administration: a person's own
 * notifications are in their product's bell.
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PageHeader, MatButtonModule, RouterLink],
  host: { class: 'na-page' },
  styles: `:host { display: block; max-width: 640px; padding: 32px 16px; }`,
  template: `
    <jc-page-header [title]="title()" />
    @if (embeddedText(); as text) {
      <p [attr.data-testid]="shown() === 'none' ? 'no-access' : 'no-access-' + shown()">{{ text }}</p>
    } @else { @switch (shown()) {
      @case ('unavailable') {
        <p data-testid="no-access-unavailable">What you may administer couldn't be read just now.</p>
      }
      @case ('tenant') {
        <p data-testid="no-access-tenant">The link names a tenant you don't administer, or isn't a tenant's link.</p>
      }
      @case ('unknown') {
        <p data-testid="no-access-unknown">The link names a tenant this deployment doesn't know.</p>
      }
      @case ('inactive') {
        <p data-testid="no-access-inactive">This tenant isn't active (suspended, or being removed): its notifications can't be administered now.</p>
      }
      @case ('starting') {
        <p data-testid="no-access-starting">This tenant is still being set up. Try again in a moment.</p>
      }
      @case ('platform') {
        @if (answer().platformAdmin) {
          <p data-testid="no-access-platform">No tenant has a linked application yet. <a [routerLink]="applications">Register an application</a>
            and link it to a tenant; its notifications are then administered here.</p>
        } @else {
          <p data-testid="no-access-platform">No tenant has a linked application yet. Once a platform admin registers one and links it to a
            tenant, its notifications are administered here.</p>
        }
      }
      @case ('page') {
        <p data-testid="no-access-page">This page isn't part of this deployment's notifications.</p>
      }
      @case ('platform-only') {
        <p data-testid="no-access-platform-only">Applications and their tenants are kept by platform admins, and your account isn't one.</p>
      }
      @default {
        <p data-testid="no-access">Your account doesn't administer the notifications of any tenant. Your own notifications are in the bell of
          the product you use; to administer a tenant's, ask its administrator for the tenant admin role.</p>
      }
    } }
    @if (failed()) { <p class="na-error" role="alert" data-testid="no-access-still">Still couldn't be read. Try again in a moment.</p> }
    <button mat-stroked-button type="button" (click)="tryAgain()" [attr.aria-disabled]="busy() ? 'true' : null" [attr.aria-busy]="busy() ? 'true' : null" data-testid="no-access-retry">{{ shown() === 'unavailable' ? 'Retry' : 'Try again' }}</button>`,
})
export class NoAccessPage {
  private readonly access = inject(AccessService);
  private readonly router = inject(Router);
  private readonly options = inject(NOTIFICATIONS_ADMIN_OPTIONS);
  private readonly base = normalizeBasePath(this.options.basePath);
  protected readonly applications = under(this.base, 'applications');
  /** The guard's reason, and the link the user opened (query parameters). */
  readonly reason = input<NoAccessReason>();
  readonly returnUrl = input<string>();

  // Read for "nothing to administer" (the answer picks the text, and a failed read says so, whatever the link's reason) and for a failed
  // read: the other reasons name theirs already.
  protected readonly answer = toSignal(toObservable(this.reason).pipe(
    switchMap(r => !r || r === 'none' || r === 'unavailable' ? this.access.load() : of(EMPTY_ACCESS))), { initialValue: EMPTY_ACCESS });
  protected readonly shown = computed(() => {
    const reason = this.reason();
    if (reason && reason !== 'none') return reason;
    if (this.answer().unavailable) return 'unavailable';
    return this.answer().allTenants ? 'platform' : 'none';
  });
  /** What an embedded host says where the service names a tenant (no tenant, no link to the applications); the reasons not here name none. */
  protected readonly embeddedText = computed(() => this.options.embedded ? EMBEDDED_TEXT[this.shown()] : undefined);
  protected readonly busy = signal(false);
  /** The last Retry read failed again. */
  protected readonly failed = signal(false);

  /** A failed read is "couldn't load" (retry); only a refusal or an empty grant is "no access". */
  protected readonly title = computed(() => this.shown() === 'unavailable' ? "Couldn't load what you may administer" : 'No access here');

  /**
   * The access afresh (a tenant granted meanwhile, the API back), then the link opened (its guards decide again). A read that fails again
   * stays here and says so: navigating to the same no-access link would be ignored by the router.
   */
  protected async tryAgain(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.failed.set(false);
    this.access.refresh();
    try {
      const answer = await firstValueFrom(this.access.load());
      if (answer.unavailable) { this.failed.set(true); return; }
    } finally {
      this.busy.set(false);
    }
    const back = this.returnUrl();
    // Only a path of this app (a link can't send the user elsewhere), never this page again.
    const safe = back && back.startsWith('/') && !back.startsWith('//') && !back.split('?')[0].endsWith('/no-access') ? back : this.base;
    void this.router.navigateByUrl(safe);
  }
}
