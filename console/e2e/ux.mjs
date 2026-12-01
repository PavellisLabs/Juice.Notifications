// M59 (the Console UX audit): at 390 px the table pages never scroll the page sideways (a wide table scrolls in its own box); a viewer's menu
// has no notifications entries while an admin's has them; Routes with no target to send to says why Create is off and links to where a target
// is added; the badge colours meet WCAG AA; the type scale is the core Console's (13 px body); a tenant is named by its name or its id.
//
//   BASE=http://localhost:4300 node e2e/ux.mjs        (ng serve of this console, the local stack up)
import { launch, signIn, close, check, shot, finish, testTenant } from './lib.mjs';

const problems = [];
const browser = await launch();

/** The tenant pages whose tables the audit found pushing the page sideways, and the others with tables. */
const TABLE_PAGES = ['deliveries', 'notifications', 'integrations', 'correlations', 'routes', 'mutes', 'storms', 'types', 'subscribers', 'allowlist'];

/** The page's own sideways scroll: the document, and the layout's content area (what scrolls when a table is wider than the screen). */
const overflow = page => page.evaluate(() => ({
  document: document.documentElement.scrollWidth - document.documentElement.clientWidth,
  content: Math.max(0, ...[...document.querySelectorAll('mat-sidenav-content')].map(el => el.scrollWidth - el.clientWidth)),
  tables: [...document.querySelectorAll('table.na-table')].map(t => ({ own: getComputedStyle(t).overflowX, scrolls: t.scrollWidth > t.clientWidth + 1 })),
}));

// The menu: tess (a tenant admin) has the entries, ann (no admin role) has none.
{
  const tess = await signIn(browser, 'tess', problems, { path: `/tenants/${testTenant}` });
  await tess.getByTestId('tenant-bar').waitFor({ timeout: 15000 });
  await tess.locator('mat-sidenav mat-list-item').first().waitFor({ timeout: 15000 }).catch(() => {});
  const entries = await tess.locator('mat-sidenav mat-list-item').count();
  check(entries >= 7, `tess's menu has the notifications entries (${entries})`, problems);
  const named = await tess.getByTestId('tenant-name').textContent();
  check(named?.trim() === testTenant, `a tenant with no name is shown by its id (${named?.trim()})`, problems);
  const size = await tess.evaluate(() => getComputedStyle(document.querySelector('table.na-table') ?? document.querySelector('.na-tenant-page')).fontSize);
  check(size === '13px', `the page text is the core's 13px (${size})`, problems);
  await close(tess);

  const ann = await signIn(browser, 'ann', problems, { path: '/' });
  await ann.waitForURL(/\/no-access/, { timeout: 15000 }).catch(() => {});
  await ann.waitForTimeout(2500);
  const hidden = await ann.locator('mat-sidenav mat-list-item').count();
  check(hidden === 0, `ann's menu has no notifications entries (${hidden})`, problems);
  await close(ann);
}

// 390 px: the table pages, and every badge's contrast on them.
{
  const tess = await signIn(browser, 'tess', problems, { path: `/tenants/${testTenant}` });
  await tess.setViewportSize({ width: 390, height: 844 });
  for (const path of TABLE_PAGES) {
    await tess.goto(`${new URL(tess.url()).origin}/tenants/${testTenant}/${path}`);
    await tess.locator('table.na-table').first().waitFor({ timeout: 15000 }).catch(() => {});
    await tess.waitForTimeout(600);
    const o = await overflow(tess);
    check(o.document <= 1 && o.content <= 1, `${path} at 390px: the page doesn't scroll sideways (document ${o.document}, content ${o.content})`, problems);
    check(o.tables.every(t => t.own === 'auto' || !t.scrolls), `${path} at 390px: a table wider than the page scrolls in its own box`, problems);
    if (path === 'deliveries') await shot(tess, 'ux-deliveries-390');
  }
  await close(tess);
}

// Badges: every tone, as the page's own badges are made, against WCAG AA (4.5:1), light and dark.
{
  const tess = await signIn(browser, 'tess', problems, { path: `/tenants/${testTenant}/notifications` });
  await tess.getByTestId('tenant-bar').waitFor({ timeout: 15000 });
  for (const dark of [false, true]) {
    await tess.evaluate(on => document.body.classList.toggle('dark', on), dark);
    const low = await tess.evaluate(() => {
      const host = document.querySelector('.na-tenant-page');
      host.insertAdjacentHTML('beforeend', ['', 'na-ok', 'na-warn', 'na-bad'].map(c => `<span class="na-badge ${c}" data-probe>planned</span>`).join(''));
      const canvas = document.createElement('canvas').getContext('2d', { willReadFrequently: true });
      const rgba = css => { canvas.clearRect(0, 0, 1, 1); canvas.fillStyle = '#000'; canvas.fillStyle = css; canvas.fillRect(0, 0, 1, 1); return [...canvas.getImageData(0, 0, 1, 1).data]; };
      const lum = ([r, g, b]) => [r, g, b].map(v => { v /= 255; return v <= .03928 ? v / 12.92 : ((v + .055) / 1.055) ** 2.4; }).reduce((s, v, i) => s + v * [.2126, .7152, .0722][i], 0);
      const out = [...document.querySelectorAll('.na-badge')].map(b => {
        const s = getComputedStyle(b);
        const [hi, lo] = [lum(rgba(s.color)), lum(rgba(s.backgroundColor))].sort((x, y) => y - x);
        return { text: `${b.className} ${b.textContent.trim()}`, ratio: (hi + .05) / (lo + .05) };
      });
      document.querySelectorAll('[data-probe]').forEach(e => e.remove());
      return out.filter(b => b.ratio < 4.5).map(b => `${b.text} ${b.ratio.toFixed(2)}`);
    });
    check(low.length === 0, `badges meet 4.5:1 (${dark ? 'dark' : 'light'})${low.length ? `: ${low.join(', ')}` : ''}`, problems);
  }
  await close(tess);
}

// Routes with no target to send to: paul in a tenant with no integrations.
{
  const paul = await signIn(browser, 'paul', problems, { path: '/tenants/0193f0aa-0000-7000-8000-0000000000c3/routes' });
  await paul.getByTestId('route-new').click({ timeout: 15000 });
  const note = paul.getByTestId('route-no-targets');
  await note.waitFor({ timeout: 10000 }).catch(() => {});
  check(await note.count() === 1, 'a tenant with no targets: Routes says why Create is off', problems);
  check(await paul.getByTestId('route-save').isDisabled(), 'Create is off with no target to send to', problems);
  const link = paul.getByTestId('route-add-target');
  check(/\/tenants\/[^/]+\/integrations(\/|$)/.test(await link.getAttribute('href') ?? ''), 'the note links to where a target is added', problems);
  await shot(paul, 'ux-routes-no-targets');
  await close(paul);
}

// And a tenant with targets keeps Create on.
{
  const tess = await signIn(browser, 'tess', problems, { path: `/tenants/${testTenant}/routes` });
  await tess.getByTestId('route-new').click({ timeout: 15000 });
  await tess.getByTestId('route-save').waitFor({ timeout: 10000 });
  await tess.waitForTimeout(800);
  check(await tess.getByTestId('route-no-targets').count() === 0 && await tess.getByTestId('route-save').isEnabled(),
    'a tenant with targets: no note, Create on', problems);
  await close(tess);
}

await browser.close();
await finish(problems);
