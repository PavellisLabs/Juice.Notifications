import { of } from 'rxjs';
import { TypePage } from '../../../projects/juice-js/notifications-admin/src/lib/pages/type.page';
import { render, root } from './harness';

const type = (inbox?: boolean) => ({ key: 'order.paid', application: 'shop', version: 1, name: 'Paid', category: 'c', displayGroup: 'g', group: 'g',
  groupChosen: false, priority: 'normal', mandatory: false, externalRecipients: false, ...(inbox === undefined ? {} : { inbox }), correlation: '', schema: {},
  serviceType: false, versions: [], channels: [] });

const inboxRow = async (inbox?: boolean) => {
  const f = await render(TypePage, { type: () => of(type(inbox)) }, { key: 'order.paid' });
  const th = [...root(f).querySelectorAll('th')].find(e => e.textContent?.trim() === 'Inbox');
  return th?.nextElementSibling?.textContent?.trim();
};

describe('a type page Inbox row (#105)', () => {
  it('InboxFalse_No', async () => expect(await inboxRow(false)).toBe('no: email, chat and other channels only'));
  it('InboxTrue_Yes', async () => expect(await inboxRow(true)).toBe('yes'));
  // An API before 0.5.0 leaves the field out, and delivers to the inbox.
  it('InboxAbsent_Yes', async () => expect(await inboxRow()).toBe('yes'));
});

describe('a type page Schema block (0.6.1)', () => {
  // A long schema scrolls inside its box: the box takes the keyboard focus and is a named region, as the scrolling tables are (axe scrollable-region-focusable).
  it('Schema_IsAFocusableNamedRegion', async () => {
    const f = await render(TypePage, { type: () => of(type()) }, { key: 'order.paid' });
    const pre = root(f).querySelector('[data-testid="type-schema"]')!;
    expect([pre.getAttribute('tabindex'), pre.getAttribute('role'), pre.getAttribute('aria-label')]).toEqual(['0', 'region', 'Schema']);
  });
});
