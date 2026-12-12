import { afterNextRender, ChangeDetectionStrategy, ChangeDetectorRef, Component, computed, DestroyRef, Directive, effect, ElementRef, forwardRef, inject, Injector, input, Signal, signal, untracked, WritableSignal } from '@angular/core';
import { FormsModule, NgControl } from '@angular/forms';
import { ManagedBy, Match, PRIORITIES, Priority, Problem } from '../core/models';
import { Observable, Subscription } from 'rxjs';
import { problemText } from './ui';
import { JuiceField, JuiceFieldError, JuiceInput, JuiceSelect, JuiceOption, JuiceButton, JuiceIconButton } from '@juice-js/ui';
import { JuiceIcon } from '@juice-js/icons';

/** One refused field: its JSON pointer, and a message that names the field and the rule. */
export interface FieldIssue { pointer: string; message: string }
/** One rule of a form: nothing when it holds, else what is wrong (one issue, or one per list entry). */
export type Check = () => FieldIssue | FieldIssue[] | null;

/**
 * Runs every check, never stopping at the first, so a form shows all its problems in one submit. A list's entries are named in the
 * message ("Port 99999 (entry 3): ...").
 */
export function validateAll(checks: Check[]): FieldIssue[] {
  const issues: FieldIssue[] = [];
  for (const check of checks) {
    const found = check();
    if (found) issues.push(...(Array.isArray(found) ? found : [found]));
  }
  return issues;
}

/** Whether a pointer is under `spec`: `/a` takes `/a` and `/a/b`; `/a$` takes `/a` only. */
function under(pointer: string, spec: string): boolean {
  return spec.endsWith('$') ? pointer === spec.slice(0, -1) : pointer === spec || pointer.startsWith(spec + '/');
}

/**
 * A form's answer from the API (phase-4c-plan I54) or from the form itself: the field errors, by JSON pointer, shown inside their fields;
 * anything else (a conflict, a refusal) as one sentence. A change raced by another (`concurrent_change`) says to reload.
 */
export class FormErrors {
  private readonly problem = signal<{ body: Problem | null; text: string; local?: boolean } | null>(null);

  /** The errors, by pointer; empty when there are none. */
  readonly fields = computed(() => this.problem()?.body?.errors ?? []);
  /** How many field errors the form shows (its marked fields, and the ones listed for lack of a field). */
  readonly count: Signal<number> = computed(() => new Set(this.fields().map(e => e.pointer)).size);
  /** Whether the save lost a race: the row changed (or appeared) since the form read it. */
  readonly conflict = computed(() => this.problem()?.body?.code === 'concurrent_change');
  /**
   * The sentence for the whole form: how many fields to fix, the API's own sentence, or the reload advice for a conflict. It never points
   * below: the errors are in the fields (and the list above it), not under it.
   */
  readonly summary = computed(() => {
    const p = this.problem();
    if (!p) return '';
    if (this.conflict()) return 'Someone changed this meanwhile. Reload to see what is there now, then make your change again.';
    const n = this.count();
    return n ? `Fix the ${n} marked field${n === 1 ? '' : 's'}.` : p.local ? '' : p.text;
  });
  /** Bumped when errors arrive: the fields that show one offer themselves for the focus. */
  readonly focusTick = signal(0);
  private candidate: HTMLElement | null = null;
  private focusTimer: ReturnType<typeof setTimeout> | undefined;

  set(error: unknown): void {
    const e = error as { error?: Problem | string | null };
    this.problem.set({ body: typeof e?.error === 'object' ? e.error : null, text: problemText(error) });
    this.focusTick.update(n => n + 1);
  }

  /** Marks every issue at once (the form's own refusal: nothing was sent). No issues clears the errors. */
  localAll(issues: FieldIssue[]): void {
    if (!issues.length) {
      this.clear();
      return;
    }
    this.problem.set({ body: { errors: issues.map(i => ({ pointer: i.pointer, message: i.message })) }, text: issues[0].message, local: true });
    this.focusTick.update(n => n + 1);
  }

  /** A pointer's own error, as from the form (a JSON text that doesn't parse, before anything is sent). */
  local(pointer: string, message: string): void {
    this.localAll([{ pointer, message }]);
  }

  clear(): void {
    this.problem.set(null);
  }

  /** What a field's edit does to its errors: those under the pointers go (`/a$` is `/a` alone); the rest stay until the next submit. */
  drop(pointers: string[]): void {
    const p = this.problem();
    const errors = p?.body?.errors;
    if (!p || !errors?.length) return;
    const rest = errors.filter(e => !pointers.some(s => under(e.pointer, s)));
    if (rest.length === errors.length) return;
    this.problem.set(rest.length ? { ...p, body: { ...p.body, errors: rest } } : null);
  }

  /** The errors for any of `pointers` (`a|b`; `/a$` is `/a` alone), with their pointers. */
  of(pointers: string): { pointer: string; message: string }[] {
    const specs = pointers.split('|');
    return this.fields().filter(e => specs.some(s => under(e.pointer, s)));
  }

  /** A field with an error offers itself: once all have, the first in the document takes the focus. */
  offerFocus(el: HTMLElement): void {
    if (!this.candidate || this.candidate.compareDocumentPosition(el) & Node.DOCUMENT_POSITION_PRECEDING) this.candidate = el;
    this.focusTimer ??= setTimeout(() => {
      const c = this.candidate;
      this.candidate = null;
      this.focusTimer = undefined;
      if (c?.isConnected) c.focus();
    });
  }

  /** The messages for `pointer` and the fields under it (`/match` also takes `/match/labels/env`). */
  at(pointer: string): string[] {
    return this.fields().filter(e => e.pointer === pointer || e.pointer.startsWith(pointer + '/')).map(e => e.message);
  }

  /** The messages for exactly `pointer`. */
  exactly(pointer: string): string[] {
    return this.fields().filter(e => e.pointer === pointer).map(e => e.message);
  }

  /**
   * Field errors no field of the form shows, so none is lost: `shown` are the pointers it has (an entry takes what is under it, `/a$` only
   * `/a`), or a test of a pointer for a form whose fields come and go.
   */
  others(shown: string[] | ((pointer: string) => boolean)): { pointer: string; message: string }[] {
    return this.fields().filter(e => !(typeof shown === 'function' ? shown(e.pointer) : shown.some(p => under(e.pointer, p))));
  }
}

/**
 * Sends a form's save: busy while it runs, the API's refusal on the form's errors (then `failed`), `done` with what it answered. The
 * subscription lets a page that moves on (another type) drop the answer.
 */
export function submit<T>(call: Observable<T>, busy: WritableSignal<boolean>, errors: FormErrors, done: (value: T) => void, failed?: () => void): Subscription {
  // A second Save (a double click, Enter) while one runs sends nothing: the first answers for both.
  if (busy()) return Subscription.EMPTY;
  busy.set(true);
  errors.clear();
  return call.subscribe({
    next: value => { busy.set(false); done(value); },
    error: e => { busy.set(false); errors.set(e); failed?.(); },
  });
}

/**
 * A row's action (a delete, a cancel): busy while it runs, its refusal as the row's sentence, the confirmation disarmed either way, then
 * `done` (on success) or `failed`.
 */
export function rowAction(call: Observable<unknown>, o: { busy: WritableSignal<boolean>; error: WritableSignal<string>; disarm: () => void;
  done: () => void; failed?: () => void }): Subscription {
  o.busy.set(true);
  o.error.set('');
  return call.subscribe({
    next: () => { o.busy.set(false); o.disarm(); o.done(); },
    error: e => { o.busy.set(false); o.disarm(); o.error.set(problemText(e)); o.failed?.(); },
  });
}

/**
 * Saves still running for what a page shows now: `cancel` drops their answers when it moves on (another tenant, type, subscriber or
 * group), so one sent for the last never lands on the next.
 */
export class Pending {
  private running: Subscription[] = [];

  track(s: Subscription): void {
    this.running = [...this.running.filter(p => !p.closed), s];
  }

  cancel(): void {
    this.running.forEach(s => s.unsubscribe());
    this.running = [];
  }
}

/**
 * Runs `act` whenever `source` changes (and once at the start), outside of tracking. For a page Angular reuses across tenants (or keys):
 * a form opened for one must not save into the next. Call it in a constructor or a field initializer.
 */
export function whenChanged(source: () => unknown, act: () => void): void {
  effect(() => {
    source();
    untracked(act);
  });
}

/** The first enabled field inside `root` (a selector). */
export const firstField = (root: string) => `${root} :is(input, select, textarea, [role="combobox"]):not([disabled])`;

/**
 * Call in a field initializer. The returned function focuses, after the next render, the first of the selectors that matches in the page:
 * into a form just opened, or back to the control that opened it (the later selectors are the fallback when that control is gone).
 */
export function focuser(): (...selectors: (string | null)[]) => void {
  const host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  const injector = inject(Injector);
  let destroyed = false;
  inject(DestroyRef).onDestroy(() => destroyed = true);
  // A save that finishes after the page is gone has nothing to focus (and no injector to render with).
  // A microtask later: ngModel disables a field (the key of a form that edits) in one, so it is still enabled during the render.
  return (...selectors) => {
    if (destroyed) return;
    afterNextRender(() => queueMicrotask(() => {
      for (const s of selectors) {
        const el = s && host.querySelector<HTMLElement>(s);
        if (el) return el.focus();
      }
    }), { injector });
  };
}

/** Whether a number field holds a number: a cleared one reads null (or ''), which Number() would send as 0. */
export function isBlankNumber(value: unknown): boolean {
  return value === null || value === undefined || String(value).trim() === '' || !Number.isFinite(Number(value));
}

/** A JSON pointer's segment for a name (`a/b` → `a~1b`), as the API escapes it. */
export function pointerSegment(name: string): string {
  return name.replace(/~/g, '~0').replace(/\//g, '~1');
}

/**
 * Marks a form control (`[juiceInput]`, `<juice-select>`) as refused while its form has errors for its pointer (`/a|/b` for several,
 * `/a$` for `/a` alone). The errors themselves are `<juice-field-error hint="Patterns, comma-separated; * for any run of characters. Empty: any type.">` children of the control's `<juice-field>`, one per message:
 *
 *   `@for (e of errors.of('/key'); track $index) { <juice-field-error data-testid="field-error" [attr.data-pointer]="e.pointer">{{ e.message }}</juice-field-error> }`
 *
 * A refused control carries the refusal as its own error (`server`) and is marked touched: Juice UI shows a control's error edge and
 * `aria-invalid` from its validity once touched, so they show at once, empty or not. Its next edit revalidates it, which clears `server`. An edit of the control drops its errors, and the first marked control in the document takes the focus when errors arrive.
 */
@Directive({
  selector: '[naError]',
  // Not `change`: it fires on blur, when the focus leaves for the first marked field after a submit, and would take the errors it just showed.
  host: { '(input)': 'edited()', '(valueChange)': 'edited()' },
})
export class NaFieldError {
  readonly naError = input.required<FormErrors>();
  readonly naPointer = input.required<string>();
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly control = inject(NgControl, { self: true, optional: true });
  private readonly view = inject(ChangeDetectorRef);
  constructor() {
    let seen: number | null = null;
    effect(() => {
      const errors = this.naError();
      const tick = errors.focusTick();
      const refused = errors.of(this.naPointer()).length > 0;
      untracked(() => {
        if (refused) {
          this.control?.control?.setErrors({ ...this.control.control.errors, server: true });
          this.control?.control?.markAsTouched();
          // Juice UI reads a control's validity when its view is checked: this runs after that check, so ask for another.
          this.view.markForCheck();
        }
        // The tick this control was made under is not news.
        if (seen === null) seen = tick;
        else if (tick !== seen) {
          seen = tick;
          // A select's host doesn't take the focus; its trigger (the combobox) does.
          if (refused) errors.offerFocus(this.element.querySelector<HTMLElement>('[role="combobox"]') ?? this.element);
        }
      });
    });
  }
  protected edited(): void {
    this.naError().drop(this.naPointer().split('|'));
  }
}
/** A form's sentence (how many fields to fix, or what the API said), and the field errors it has no field for (with their pointers). */
@Component({
  selector: 'na-form-errors',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [JuiceButton],
  template: `
    @if (errors().summary()) {
      <div class="na-error na-small" role="alert" data-testid="form-error">{{ errors().summary() }}
        @if (errors().conflict() && reload()) { <button juiceButton variant="ghost" type="button" (click)="reload()!()" data-testid="form-reload">Reload</button> }
      </div>
    }
    @for (e of errors().others(shown()); track $index) {
      <div class="na-error na-small" data-testid="field-error" [attr.data-pointer]="e.pointer"><span class="na-mono">{{ e.pointer }}</span>: {{ e.message }}</div>
    }`,
})
export class FormErrorsComponent {
  readonly errors = input.required<FormErrors>();
  readonly shown = input<string[] | ((pointer: string) => boolean)>([]);
  readonly reload = input<(() => void) | null>(null);
}
/** Who owns a row, when it isn't the API: such a row is shown, not edited. */
export function managedNote(managedBy: ManagedBy | undefined): string {
  return managedBy === 'config' ? "From the deployment's configuration: change it there."
    : managedBy === 'service' ? "The service's own: it can't be changed or deleted." : '';
}
/**
 * A key as the API takes it: 1–63 lowercase letters, digits or hyphens, starting with a letter. The hyphen is escaped: browsers compile an
 * input's `pattern` with the `v` flag, where a bare `-` in a class is a syntax error and the pattern is dropped.
 */
export const KEY_PATTERN = '[a-z][a-z0-9\\-]{0,62}';
/** A match as a form edits it: types one per line or comma, a row per label matcher, a minimum priority or none. */
export interface MatchDraft { types: string; labels: { name: string; matcher: string }[]; minPriority: Priority | ''; }
export function matchDraft(match: Match | null | undefined): MatchDraft {
  const types = match?.type === undefined ? [] : Array.isArray(match.type) ? match.type : [match.type];
  return {
    types: types.join(', '),
    labels: Object.entries(match?.labels ?? {}).map(([name, matcher]) => ({ name, matcher })),
    minPriority: match?.minPriority ?? '',
  };
}
/** The draft as the API takes it: one type as a string, several as a list, empty parts left out (`{}` matches everything). */
export function matchOf(draft: MatchDraft): Match {
  const match: Match = {};
  const types = typesOf(draft);
  if (types.length === 1) match.type = types[0];
  else if (types.length > 1) match.type = types;
  const labels = draft.labels.filter(l => l.name.trim() || l.matcher.trim());
  if (labels.length) match.labels = Object.fromEntries(labels.map(l => [l.name.trim(), l.matcher.trim()]));
  if (draft.minPriority) match.minPriority = draft.minPriority;
  return match;
}
/**
 * What {@link matchOf} can't send as typed: a label matcher without a name, or one name twice (an object keeps one of them, so the other
 * condition would vanish without a word). Every such row, in one list; empty when the draft is fine.
 */
/**
 * The form's own pointer for a label row: under `/match/labels/` and then an empty segment, which no label name (so no API pointer) can
 * be, so a label named "1" or "#1" never collides with it.
 */
const ROW_POINTER = '/match/labels//';
export function matchIssues(draft: MatchDraft): FieldIssue[] {
  const issues: FieldIssue[] = [];
  const seen = new Set<string>();
  draft.labels.forEach((label, i) => {
    const name = label.name.trim();
    if (!name && !label.matcher.trim()) return;
    if (!name) {
      issues.push({ pointer: `${ROW_POINTER}${i + 1}`, message: `Label matcher ${i + 1} needs a label name: each matcher names its label.` });
    } else if (seen.has(name)) {
      // Its own pointer, by row: it is shown on that row, and typing in another row leaves it be.
      issues.push({ pointer: `${ROW_POINTER}${i + 1}`,
        message: `The label ${name} is matched twice (matcher ${i + 1}): one matcher per label (in(a,b) takes several values).` });
    }
    seen.add(name);
  });
  return issues;
}
/** The draft's type patterns, as {@link matchOf} sends them: whitespace and commas separate them, empty parts are nothing. */
function typesOf(draft: MatchDraft): string[] {
  return draft.types.split(/[\s,]+/).map(t => t.trim()).filter(Boolean);
}
/** Whether the draft names nothing to match: no type, no label (one with a name) and no minimum priority, so it takes every notification. */
export const everyNotification = (draft: MatchDraft): boolean =>
  !typesOf(draft).length && !draft.labels.some(l => l.name.trim()) && !draft.minPriority;
/** A match in one line, for a list: `sample.alert.* · env=prod · severity in(high,critical) · high and above`. */
export function matchText(match: Match | null | undefined): string {
  const parts: string[] = [];
  if (match?.type !== undefined) parts.push(Array.isArray(match.type) ? match.type.join(', ') : match.type);
  for (const [name, matcher] of Object.entries(match?.labels ?? {})) {
    parts.push(/^(=|!=|=~|in\()/.test(matcher) ? `${name} ${matcher}` : `${name}=${matcher}`);
  }
  if (match?.minPriority) parts.push(`${match.minPriority} and above`);
  return parts.length ? parts.join(' · ') : 'every notification';
}
/**
 * A route's or a mute's match (design §6.3): type patterns (`*` for any run of characters), label matchers (`value`, `=value`, `!=value`,
 * `=~regex`, `in(a,b)`) and a minimum priority. The API's errors under `/match` show on their parts.
 */
@Component({
  selector: 'na-match-editor',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, NaFieldError, JuiceField, JuiceFieldError, JuiceInput, JuiceSelect, JuiceOption, JuiceButton, JuiceIconButton, JuiceIcon],
  template: `
    <div class="na-form-grid">
      <juice-field class="na-field-lg" label="Types">
        <input juiceInput [name]="name() + '-types'" [(ngModel)]="draft().types" [disabled]="disabled()" placeholder="sample.alert.*, sample.job.failed"
          data-testid="match-types" [naError]="errors()" naPointer="/match/type|/match$">
        @for (e of errors().of('/match/type|/match$'); track $index) {
          <juice-field-error data-testid="field-error" [attr.data-pointer]="e.pointer">{{ e.message }}</juice-field-error>
        }</juice-field>
      <juice-field class="na-field-sm" label="Minimum priority">
        <juice-select [name]="name() + '-priority'" [(ngModel)]="draft().minPriority" [disabled]="disabled()" data-testid="match-priority"
          [naError]="errors()" naPointer="/match/minPriority">
          <juice-option value="">Any</juice-option>
          @for (p of priorities; track p) { <juice-option [value]="p">{{ p }}</juice-option> }
        </juice-select>
        @for (e of errors().of('/match/minPriority'); track $index) {
          <juice-field-error data-testid="field-error" [attr.data-pointer]="e.pointer">{{ e.message }}</juice-field-error>
        }</juice-field>
    </div>
    @for (label of draft().labels; track $index; let i = $index) {
      <div class="na-form-grid" data-testid="match-label">
        <juice-field class="na-field-sm" label="Label">
          <input juiceInput [name]="name() + '-label-' + i" [(ngModel)]="label.name" [disabled]="disabled()" data-testid="match-label-name"
            [naError]="errors()" [naPointer]="labelPointer(label, i)">
          @for (e of errors().of(labelPointer(label, i)); track $index) {
            <juice-field-error data-testid="field-error" [attr.data-pointer]="e.pointer">{{ e.message }}</juice-field-error>
          }</juice-field>
        <juice-field class="na-field-md" label="Matches">
          <input juiceInput [name]="name() + '-matcher-' + i" [(ngModel)]="label.matcher" [disabled]="disabled()" placeholder="prod, !=dev, in(high,critical)"
            data-testid="match-label-matcher"></juice-field>
        @if (!disabled()) {
          <button juiceIconButton type="button" (click)="removeLabel(i)" aria-label="Remove the label matcher"><juice-icon name="x" /></button>
        }
      </div>
    }
    <!-- The labels as a whole (the API's "Up to N label matchers"): no row owns it. -->
    @for (e of orphans(); track $index) {
      <div class="na-error na-small" data-testid="field-error" [attr.data-pointer]="e.pointer">{{ e.message }}</div>
    }
    @if (!disabled()) {
      <button juiceButton variant="ghost" type="button" (click)="draft().labels.push({ name: '', matcher: '' })" data-testid="match-add-label">Add a label matcher</button>
    }`,
})
export class MatchEditorComponent {
  readonly draft = input.required<MatchDraft>();
  readonly errors = input.required<FormErrors>();
  readonly disabled = input(false);
  /** Names the inputs apart when a page has two editors. */
  readonly name = input('match');
  protected readonly priorities = PRIORITIES;

  /** Removes a row; the form's own row errors go (they are by position: the rows after it moved), the next submit finds them again. */
  protected removeLabel(i: number): void {
    this.draft().labels.splice(i, 1);
    this.errors().drop([ROW_POINTER.slice(0, -1)]);
  }

  /** Errors under `/match` no field here shows (the labels as a whole, a label no row has, a part this editor lacks): listed, never only counted. */
  protected orphans(): { pointer: string; message: string }[] {
    const names = new Set(this.draft().labels.map(l => pointerSegment(l.name.trim())));
    return this.errors().of('/match').filter(e => {
      const p = e.pointer;
      if (p === '/match' || p === '/match/type' || p.startsWith('/match/type/') || p === '/match/minPriority' || p.startsWith('/match/minPriority/')) return false;
      if (p.startsWith(ROW_POINTER)) return false;
      const label = /^\/match\/labels\/([^/]+)/.exec(p);
      return !label || !names.has(label[1]);
    });
  }

  /** Where a label row's errors are: the form's own for this row, and the API's under the row's label name. */
  protected labelPointer(label: { name: string; matcher: string }, row: number): string {
    const name = label.name.trim();
    return `${ROW_POINTER}${row + 1}$` + (name ? '|/match/labels/' + pointerSegment(name) : '');
  }
}

/** One of a provider's `settings` (docs/providers.md), asked for as a field; `options` makes it a choice. Secrets never go here: the secret reference names them. */
export interface SettingField { key: string; label: string; hint?: string; options?: string[] }

const FROM: SettingField = { key: 'from', label: 'From', hint: "The sender's bare address." };
const FROM_NAME: SettingField = { key: 'fromName', label: 'From name', hint: 'Optional display name.' };

/** The settings each provider kind takes. A kind with none (a webhook, the chat kinds) has an empty list; a kind not here is the deployment's own. */
export const SETTINGS_FIELDS: Record<string, SettingField[]> = {
  smtp: [{ key: 'server', label: 'Server', hint: "The name of one of the deployment's SMTP servers." }, FROM, FROM_NAME],
  ses: [{ key: 'region', label: 'Region', hint: 'The AWS region, such as eu-west-1.' }, FROM, FROM_NAME,
    { key: 'configurationSet', label: 'Configuration set', hint: 'Optional; the set whose event destination publishes to SNS.' },
    { key: 'topicArn', label: 'Topic ARN', hint: 'The SNS topic SES publishes events to. Without it, callbacks are refused.' }],
  sendgrid: [FROM, FROM_NAME, { key: 'region', label: 'Region', options: ['global', 'eu'], hint: 'eu for EU subusers.' },
    { key: 'eventWebhookKey', label: 'Event webhook key', hint: 'The signed event webhook\'s verification key. Without it, callbacks are refused.' }],
  twilio: [{ key: 'from', label: 'From', hint: "One of the account's numbers, or give a messaging service." },
    { key: 'messagingServiceSid', label: 'Messaging service', hint: 'A Messaging Service (MG…), instead of a number.' }],
  fcm: [{ key: 'projectId', label: 'Project id', hint: "Optional: the key's project." }],
  apns: [{ key: 'teamId', label: 'Team id' }, { key: 'keyId', label: 'Key id' }, { key: 'bundleId', label: 'Bundle id' },
    { key: 'environment', label: 'Environment', options: ['production', 'sandbox'] }],
  webpush: [{ key: 'subject', label: 'Subject', hint: 'A mailto: or https: address.' }, { key: 'publicKey', label: 'Public key', hint: 'The VAPID public key (base64url).' }],
  webhook: [], slack: [], 'slack-webhook': [], 'teams-workflow': [], telegram: [],
};

/**
 * A kind's name as the pages show it, what its secret reference names, and what its targets' addresses are (docs/providers.md); `ref`: the
 * address is a secret, given as a reference.
 */
export const KIND_HINTS: Record<string, { name: string; secret?: string; target?: string; ref?: boolean }> = {
  smtp: { name: 'Email (SMTP)', secret: "None needed: settings.server names one of the deployment's SMTP servers, which carries its own sign-in.", target: 'An email address.' },
  ses: { name: 'Email (SES)', secret: 'An AWS access key: {accessKeyId}:{secretAccessKey}.', target: 'An email address.' },
  sendgrid: { name: 'Email (SendGrid)', secret: 'The SendGrid API key.', target: 'An email address.' },
  webhook: { name: 'Webhook', secret: 'The signing secret: every request is signed with it.', target: 'An https URL (http only to an allowlisted private host).' },
  slack: { name: 'Slack', secret: 'A value {botToken}:{signingSecret}.', target: "A channel's id (C… or G…); invite the app to it." },
  'slack-webhook': { name: 'Slack (incoming webhook)', target: "The incoming webhook's URL, as an address reference (it is a secret).", ref: true },
  'teams-workflow': { name: 'Teams (workflow)', target: "The Teams workflow's URL, as an address reference (it is a secret).", ref: true },
  telegram: { name: 'Telegram', secret: "The bot's token, from BotFather.", target: "A chat's id (-100… for a group or channel) or a public channel's @name." },
  twilio: { name: 'SMS (Twilio)', secret: 'A value {accountSid}:{authToken}.', target: 'A phone number (E.164).' },
  fcm: { name: 'Push (FCM)', secret: "The service account's JSON key." },
  apns: { name: 'Push (APNs)', secret: 'The .p8 signing key (PEM).' },
  webpush: { name: 'Web push', secret: 'The VAPID private key (base64url).' },
};

/** A provider kind by its name ("Webhook", "Email (SMTP)"); one this console doesn't know, by itself and its channel. */
export function kindName(channel: string, kind: string): string {
  return KIND_HINTS[kind]?.name ?? (kind === channel ? kind : `${kind} (${channel})`);
}

/** Where a secret reference may point (I53): a name, never the secret itself. */
export const SECRET_REF_HINT = 'A reference, never the secret: env:NAME, file:/path, vault:path#field or keyvault:name, within what the deployment allows.';

/** A key's check (1–63 lowercase letters, digits or hyphens, starting with a letter), named for its form: the issue, or null. */
export function keyIssue(value: string, what: string, pointer = '/key'): FieldIssue | null {
  if (!value) return { pointer, message: `Key: give the ${what} a key, 1–63 lowercase letters, digits or hyphens, starting with a letter.` };
  if (!new RegExp(`^(?:${KEY_PATTERN})$`).test(value)) {
    return { pointer, message: 'Key: use 1–63 lowercase letters, digits or hyphens, starting with a letter.' };
  }
  return null;
}
