import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Access, AccessService, NOTIFICATIONS_ADMIN_OPTIONS, NOTIFICATIONS_ADMIN_PAGES, readAccess } from '@juice-js/notifications-admin';
import { of } from 'rxjs';
import { TenantShellPage } from '../../projects/juice-js/notifications-admin/src/lib/pages/tenant-shell.page';

/** The tenant bar (n-batch 0.2.0 t3): a tenant admin's one tenant is shown by the access answer's name, or by its id when it has none. */
describe('tenant shell header', () => {
  const tenant = '0193f0aa-0000-7000-8000-0000000000a1';

  function header(name: string | null): HTMLElement {
    const access: Access = readAccess({
      platformAdmin: false, allTenants: false, mode: 'service', pages: NOTIFICATIONS_ADMIN_PAGES.service,
      tenants: [{ id: tenant, name, rights: ['read', 'operate', 'configure'] }],
    });
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: NOTIFICATIONS_ADMIN_OPTIONS, useValue: { apiBase: '', basePath: '/notifications' } },
        { provide: AccessService, useValue: { load: () => of(access) } },
      ],
    });
    const fixture = TestBed.createComponent(TenantShellPage);
    fixture.componentRef.setInput('tenantId', tenant);
    fixture.detectChanges();
    return fixture.nativeElement.querySelector('[data-testid="tenant-name"]') as HTMLElement;
  }

  it('shows the name when the answer has one, with the id in the title', () => {
    const shown = header('Local tenant');
    expect(shown.textContent?.trim()).toBe('Local tenant');
    expect(shown.getAttribute('title')).toBe(tenant);
  });

  it('names nothing for a lone tenant that has only an id', () => {
    expect(header(null)).toBeNull();
  });

  it('lists several tenants by name (the id when it has none), the id in the title', async () => {
    const other = '0193f0aa-0000-7000-8000-0000000000b2';
    const access: Access = readAccess({
      platformAdmin: false, allTenants: false, mode: 'service', pages: NOTIFICATIONS_ADMIN_PAGES.service,
      tenants: [{ id: tenant, name: 'Local tenant', rights: ['read'] }, { id: other, name: null, rights: ['read'] }],
    });
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: NOTIFICATIONS_ADMIN_OPTIONS, useValue: { apiBase: '', basePath: '/notifications' } },
        { provide: AccessService, useValue: { load: () => of(access) } },
      ],
    });
    const fixture = TestBed.createComponent(TenantShellPage);
    fixture.componentRef.setInput('tenantId', tenant);
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('[data-testid="tenant-switcher"] .juice-select__trigger') as HTMLElement).click();
    fixture.detectChanges();
    await fixture.whenStable();
    const options = [...document.querySelectorAll<HTMLElement>('juice-option')];
    expect(options.map(o => o.textContent?.trim())).toEqual(['Local tenant', other]);
    expect(options.map(o => o.getAttribute('title'))).toEqual([tenant, other]);
  });
});
