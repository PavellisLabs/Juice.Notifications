import { booleanAttribute, ChangeDetectionStrategy, Component, Directive, ElementRef, Pipe, PipeTransform, computed, inject, input, output } from '@angular/core';
import { NOTIFICATIONS_ADMIN_OPTIONS, under } from '../core/options';
import { Problem } from '../core/models';
import { JuiceButton } from '@juice-js/ui';

// `wouldSend` (dry run) has no tone on purpose: recorded, not sent; neither done nor under way.
const OK = new Set(['delivered', 'accepted', 'planned', 'resolved', 'closed', 'enabled']);
const WARN = new Set(['held', 'pending', 'sending', 'retrying', 'planning', 'running', 'open', 'acknowledged', 'deferred', 'muted', 'optedOut', 'truncated', 'active', 'upcoming']);
const BAD = new Set(['failed', 'bounced', 'expired', 'resolverUnavailable']);

/** A state as a badge: delivered and done green, under way or held amber, failed red, the rest grey. */
@Component({
  selector: 'na-badge',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span class="na-badge" [class.na-ok]="tone() === 'ok'" [class.na-warn]="tone() === 'warn'" [class.na-bad]="tone() === 'bad'"
    [attr.data-state]="state()">{{ label() }}</span>`,
})
export class Badge {
  readonly state = input.required<string>();
  protected readonly tone = computed(() => OK.has(this.state()) ? 'ok' : WARN.has(this.state()) ? 'warn' : BAD.has(this.state()) ? 'bad' : 'none');
  protected readonly label = computed(() => words(this.state()));
}

/**
 * A failed read: what went wrong and a Retry. A page shows it instead of the list's empty row, so a list that could not be read never
 * says "none yet". An alert is announced when it appears; Retry is a plain button in the tab order and takes no focus by itself.
 */
@Component({
  selector: 'na-load-error',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [JuiceButton],
  template: `<p class="na-error na-load-error" role="alert">{{ message() }}
    <button juiceButton variant="ghost" type="button" (click)="retry.emit()" data-testid="retry-load">Retry</button></p>`,
})
export class LoadError {
  readonly message = input.required<string>();
  readonly retry = output<void>();
}

/**
 * Why a control is off for this user: one line a page's disabled controls point at (`aria-describedby` its `id`). Empty and hidden when
 * the user has the right. The roles are the service's (`notifications-tenant-admin`, `notifications-operator`); an embedded host names no tenant.
 */
@Component({
  selector: 'na-needs-role',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[hidden]': 'allowed()' },
  template: `@if (!allowed()) {
    @if (role() === 'operator') { This needs the operator role. } @else { Changing this needs the {{ embedded ? 'admin' : 'tenant admin' }} role. }
  }`,
})
export class NeedsRole {
  readonly allowed = input.required<boolean>();
  readonly role = input<'admin' | 'operator'>('admin');
  protected readonly embedded = inject(NOTIFICATIONS_ADMIN_OPTIONS).embedded;
}

/**
 * A button that is off but still reachable: its `[disabled]` becomes `aria-disabled` (Juice UI draws it disabled), never the native
 * attribute, so it stays in the tab order and can point at why (`aria-describedby`). Pressed, it does nothing: this listener runs before
 * the template's `(click)`, so it stops the action and a form submit.
 */
@Directive({
  selector: 'button[disabledInteractive]',
  host: { '[attr.aria-disabled]': 'disabled() ? "true" : null' },
})
export class DisabledInteractive {
  readonly disabled = input(false, { transform: booleanAttribute });

  constructor() {
    const button = inject<ElementRef<HTMLButtonElement>>(ElementRef).nativeElement;
    button.addEventListener('click', event => {
      if (this.disabled()) {
        event.preventDefault();
        event.stopImmediatePropagation();
      }
    });
  }
}

/** A scroll box (a table's, a long schema), reachable by keyboard when it scrolls: focusable, and a named region (the value is the name). */
@Directive({
  selector: '[naTableScroll]',
  host: { tabindex: '0', role: 'region', '[attr.aria-label]': 'naTableScroll()' },
})
export class NaTableScroll {
  readonly naTableScroll = input.required<string>();
}

/** `optedOut` → `opted out`, `resolverUnavailable` → `resolver unavailable`. */
export function words(value: string | null | undefined): string {
  return (value ?? '').replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase();
}

/** A tenant page's link: `['deliveries', id] | naTenant: tenantId` → `['/tenants', tenantId, 'deliveries', id]` under the mount; with no tenant when embedded. */
@Pipe({ name: 'naTenant' })
export class TenantLinkPipe implements PipeTransform {
  private readonly options = inject(NOTIFICATIONS_ADMIN_OPTIONS);
  transform(segments: unknown[], tenantId: string): unknown[] {
    return [under(this.options.basePath, this.options.embedded ? '' : `tenants/${tenantId}`), ...segments];
  }
}

/** What went wrong, for a page: the API's own sentence when it gave one. */
export function problemText(error: unknown): string {
  if (!error) return '';
  const e = error as { status?: number; error?: Problem | string | null; message?: string };
  const problem = typeof e.error === 'object' ? e.error : null;
  if (e.status === 0) return "The API couldn't be reached.";
  if (e.status === 401) return 'Your sign-in has ended: sign in again.';
  if (e.status === 403) return problem?.detail ?? "You don't administer this tenant.";
  // A gateway's or the server's own failure says no more than its status's title ("Service Unavailable"), or is a proxy's HTML page:
  // a sentence, with the status.
  const markup = typeof e.error === 'string' && /^\s*</.test(e.error);
  if (((problem && !problem.detail) || markup) && e.status && e.status >= 500) {
    return [502, 503, 504].includes(e.status) ? `The service is unavailable (${e.status}).` : `The service failed (${e.status}).`;
  }
  // A text body is shown only when it is text: markup (a proxy's error page) never is.
  const text = typeof e.error === 'string' && e.error && !markup ? e.error : null;
  return problem?.detail ?? problem?.title ?? text ?? e.message ?? 'Something went wrong.';
}

/** A date-time input's value (local, minutes) as an ISO instant, or undefined. */
export function instant(local: string | null | undefined): string | undefined {
  if (!local) return undefined;
  const at = new Date(local);
  return isNaN(at.getTime()) ? undefined : at.toISOString();
}

/** An ISO instant as a date-time input's value (local, minutes). */
export function localInput(iso: string | null | undefined): string {
  if (!iso) return '';
  const at = new Date(iso);
  if (isNaN(at.getTime())) return '';
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${at.getFullYear()}-${pad(at.getMonth() + 1)}-${pad(at.getDate())}T${pad(at.getHours())}:${pad(at.getMinutes())}`;
}
