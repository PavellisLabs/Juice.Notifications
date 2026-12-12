import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { FormsModule } from '@angular/forms';
import { JuiceField, JuiceFieldError, JuiceInput, JuiceOption, JuiceSelect } from '@juice-js/ui';
import { FormErrors, NaFieldError } from '../../../projects/juice-js/notifications-admin/src/lib/shared/forms';

// notifications-admin 0.6.0 (#111): the API's field errors on Juice UI fields. They show at once after a refused save, before any touch,
// with aria-invalid on the control; a select is labelled by its field; an edit drops the control's errors.
@Component({
  imports: [FormsModule, JuiceField, JuiceFieldError, JuiceInput, JuiceSelect, JuiceOption, NaFieldError],
  template: `
    <juice-field label="Name">
      <input juiceInput name="name" [(ngModel)]="name" [naError]="errors" naPointer="/name" data-testid="name">
      @for (e of errors.of('/name'); track $index) { <juice-field-error data-testid="field-error" [attr.data-pointer]="e.pointer">{{ e.message }}</juice-field-error> }
    </juice-field>
    <juice-field label="Priority">
      <juice-select name="priority" [(ngModel)]="priority" [naError]="errors" naPointer="/priority" data-testid="priority">
        <juice-option value="">Any</juice-option><juice-option value="high">high</juice-option>
      </juice-select>
      @for (e of errors.of('/priority'); track $index) { <juice-field-error data-testid="field-error" [attr.data-pointer]="e.pointer">{{ e.message }}</juice-field-error> }
    </juice-field>`,
})
class Host {
  readonly errors = new FormErrors();
  name = '';
  priority = '';
}

async function render() {
  TestBed.resetTestingModule();
  const fixture = TestBed.createComponent(Host);
  fixture.detectChanges();
  await fixture.whenStable();
  const settle = async () => { fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges(); };
  return { fixture, el: fixture.nativeElement as HTMLElement, settle };
}

const refuse = (h: Host) => h.errors.set({ error: { title: 'Invalid', errors: [{ pointer: '/name', message: 'Name is required.' },
  { pointer: '/priority', message: 'Priority must be one of high, critical.' }] } });

describe('notifications-admin 0.6.0: field errors on Juice UI fields', () => {
  it('Errors_ShowAtOnce_WithAriaInvalid_BeforeAnyTouch', async () => {
    const { fixture, el, settle } = await render();
    const name = el.querySelector<HTMLInputElement>('[data-testid="name"]')!;
    expect(name.getAttribute('aria-invalid')).toBeNull();
    refuse(fixture.componentInstance);
    await settle();
    expect([...el.querySelectorAll('[data-testid="field-error"]')].map(e => e.getAttribute('data-pointer'))).toEqual(['/name', '/priority']);
    expect(el.textContent).toContain('Name is required.');
    expect(el.textContent).toContain('Priority must be one of high, critical.');
    expect(name.getAttribute('aria-invalid')).toBe('true');
    // The message is what the control is described by.
    const described = name.getAttribute('aria-describedby')!;
    expect(described && el.querySelector(`#${described.split(' ')[0]}`)?.textContent).toContain('Name is required.');
  });

  it('Select_IsLabelledByItsField', async () => {
    const { el } = await render();
    const trigger = el.querySelector('[data-testid="priority"] [role="combobox"]')!;
    expect(trigger).toBeTruthy();
    // The field's label points at the trigger (a button is labelable): its accessible name.
    const label = [...el.querySelectorAll('label')].find(l => l.getAttribute('for') === trigger.id);
    expect(label?.textContent?.trim()).toBe('Priority');
  });

  it('An_Edit_DropsTheControlsErrors_OnlyItsOwn', async () => {
    const { fixture, el, settle } = await render();
    refuse(fixture.componentInstance);
    await settle();
    const name = el.querySelector<HTMLInputElement>('[data-testid="name"]')!;
    name.value = 'x';
    name.dispatchEvent(new Event('input'));
    await settle();
    expect([...el.querySelectorAll('[data-testid="field-error"]')].map(e => e.getAttribute('data-pointer'))).toEqual(['/priority']);
  });

  it('A_RefusedSelect_First_TakesTheFocus_OnItsTrigger', async () => {
    // UX #111 M2: Provider (New channel) and Targets (New route) are selects; the focus went nowhere and stayed on Save.
    const { fixture, el, settle } = await render();
    document.body.appendChild(el);
    fixture.componentInstance.errors.set({ error: { title: 'Invalid', errors: [{ pointer: '/priority', message: 'Priority is required.' }] } });
    await settle();
    await new Promise(r => setTimeout(r));
    expect(document.activeElement).toBe(el.querySelector('[data-testid="priority"] [role="combobox"]'));
    el.remove();
  });
});
