import { HttpErrorResponse, HttpEvent, HttpHandler, HttpInterceptor, HttpRequest } from '@angular/common/http';
import { Injectable, Injector, inject } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, catchError, throwError } from 'rxjs';
import type { NoAccessReason } from './guards';
import type { Problem } from './models';
import { NOTIFICATIONS_ADMIN_OPTIONS, normalizeBasePath, under } from './options';

/** The tenant pattern's refusals (Juice.MultiTenant.AspNetCore), and what the no-access page says for each. */
const REFUSALS: Record<string, NoAccessReason> = {
  tenant_not_found: 'unknown',
  tenant_inactive: 'inactive',
  tenant_starting: 'starting',
  tenant_forbidden: 'tenant',
};

/** What an embedded host says for a refusal or a miss whose own words are missing or name a tenant. */
const PLAIN: Record<number, string> = { 403: "You don't have access to this.", 404: "That item doesn't exist here." };

const DOWN = "The notifications service didn't answer. Try again.";

/**
 * An error as an embedded host shows it: one whose title or detail names a tenant, a 403 or 404 with no detail, or any with no words of its own
 * (no body, or a body that isn't a problem: Angular's message would show the request's URL, which has the tenant) gets plain words (the
 * problem's fields, such as `errors`, stay); any other is as it came.
 */
function plain(e: HttpErrorResponse): HttpErrorResponse {
  const problem = typeof e.error === 'object' && e.error ? e.error as Problem : null;
  const said = problem ? `${problem.title ?? ''} ${problem.detail ?? ''}` : typeof e.error === 'string' ? e.error : '';
  if (!/tenant/i.test(said) && !(PLAIN[e.status] && !problem?.detail) && said.trim()) return e;
  const text = PLAIN[e.status] ?? (e.status === 0 || e.status >= 500 ? DOWN : 'Something went wrong.');
  return new HttpErrorResponse({ error: { ...problem, title: text, detail: text }, headers: e.headers, status: e.status, statusText: e.statusText, url: e.url ?? undefined });
}

/**
 * A tenant's read or action the API refused for the tenant itself (unknown, not active, still starting, not the caller's): the page can't
 * work in it, so the no-access page says why, with the link opened to try again. The guards can't tell beforehand: a platform admin
 * administers every tenant, and whether one exists and is active is the deployment's tenant directory's to say. The error still reaches
 * the page that asked.
 */
@Injectable()
export class TenantRefusalInterceptor implements HttpInterceptor {
  private readonly injector = inject(Injector);
  private readonly options = inject(NOTIFICATIONS_ADMIN_OPTIONS);

  intercept(request: HttpRequest<unknown>, next: HttpHandler): Observable<HttpEvent<unknown>> {
    const tenants = `${this.options.apiBase}/api/v1/tenants/`;
    if (!request.url.startsWith(tenants)) return next.handle(request);
    return next.handle(request).pipe(catchError((e: unknown) => {
      const code = e instanceof HttpErrorResponse && e.error && typeof e.error === 'object' ? (e.error as { code?: string }).code : undefined;
      const reason = code ? REFUSALS[code] : undefined;
      // An embedded host has no tenant to speak of, whatever the server's own words were, nor in the link: 'unknown' says the same.
      if (reason) this.show(this.options.embedded && reason === 'tenant' ? 'unknown' : reason);
      return throwError(() => e instanceof HttpErrorResponse && this.options.embedded ? plain(e) : e);
    }));
  }

  private show(reason: NoAccessReason): void {
    // The router reads through HttpClient's injector chain: asked for when needed, not at construction.
    const router = this.injector.get(Router);
    const here = router.url;
    const page = under(normalizeBasePath(this.options.basePath), 'no-access');
    if (here.split('?')[0] === page) return;
    void router.navigate([page], { queryParams: { reason, returnUrl: here }, replaceUrl: true });
  }
}
