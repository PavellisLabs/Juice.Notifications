import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { PageHeader } from '@juice-js/layout';

type PageCrumb = { label: string; link?: readonly unknown[] | string };

@Component({
  imports: [PageHeader],
  template: `<jc-page-header [title]="title" [subtitle]="subtitle" [crumbs]="crumbs">
    <button type="button" data-testid="action">Refresh</button></jc-page-header>`,
})
class Host {
  title = 'Deliveries';
  subtitle: string | null = 'Last 24 hours';
  crumbs: readonly PageCrumb[] = [{ label: 'Tenant', link: ['/tenants', 't1'] }, { label: 'sample' }];
}

async function render(change: (h: Host) => void = () => {}): Promise<HTMLElement> {
  TestBed.resetTestingModule();
  TestBed.configureTestingModule({ providers: [provideRouter([])] });
  const fixture = TestBed.createComponent(Host);
  change(fixture.componentInstance);
  fixture.detectChanges();
  await fixture.whenStable();
  return fixture.nativeElement as HTMLElement;
}

// @juice-js/layout's page header (3.2; a div, not a header, so no second banner landmark): the markup and class names the pages rely on.
describe('jc-page-header', () => {
  it('Renders_TheTitleAsTheH1_TheSubtitle_AndTheProjectedActions_AfterTheSpacer', async () => {
    const el = await render();
    const header = el.querySelector('.jc-page-header')!;
    expect(header.querySelectorAll('h1').length).toBe(1);
    expect(header.querySelector('h1.jc-page-title')?.textContent?.trim()).toBe('Deliveries');
    expect(header.querySelector('.jc-page-subtitle')?.textContent?.trim()).toBe('Last 24 hours');
    const action = header.querySelector('[data-testid="action"]')!;
    expect(action).toBeTruthy();
    expect(header.querySelector('.jc-spacer')!.compareDocumentPosition(action) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it('Renders_EachCrumb_ALinkWhenItHasOne_EachFollowedByAHiddenSeparator', async () => {
    const el = await render();
    const crumbs = [...el.querySelectorAll<HTMLElement>('.jc-crumb')];
    expect(crumbs.map(c => c.textContent?.trim())).toEqual(['Tenant', 'sample']);
    expect(crumbs[0].tagName).toBe('A');
    expect(crumbs[0].getAttribute('href')).toBe('/tenants/t1');
    expect(crumbs[1].tagName).toBe('SPAN');
    const seps = [...el.querySelectorAll<HTMLElement>('.jc-crumb-sep')];
    expect(seps.length).toBe(2);
    for (const s of seps) {
      expect(s.textContent).toBe('›');
      expect(s.getAttribute('aria-hidden')).toBe('true');
    }
    // The crumbs come before the title.
    expect(seps[1].compareDocumentPosition(el.querySelector('h1')!) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it('Omits_TheSubtitleAndCrumbs_WhenThereAreNone', async () => {
    const el = await render(h => { h.subtitle = null; h.crumbs = []; });
    expect(el.querySelector('.jc-page-subtitle')).toBeNull();
    expect(el.querySelectorAll('.jc-crumb, .jc-crumb-sep').length).toBe(0);
    expect(el.querySelector('h1.jc-page-title')?.textContent?.trim()).toBe('Deliveries');
  });
});
