// #71 (#164): a signed webhook routed to alerts, from nothing, in at most 4 inputs on 2 screens. tess makes the channel with its first target
// in one form (provider, key, secret reference, URL), presses "Route alerts to it" and then Create; an alert of a fresh type then arrives,
// signed, at the receiver. Every value the journey types or picks goes through `input`, which counts it. The allowlist is the API's (not a step
// of this flow). Taken down through the API: the route deleted, the channel disabled (one that sent can't be deleted).
import { createHmac } from 'node:crypto';
import { launch, signIn, close, check, shot, finish, base, testTenant, adminApi, producerApi, tenantPath, until, receiver } from './lib.mjs';

const run = Date.now().toString(36);
const hookSecret = 'test-signing-secret'; // NOTIFICATIONS_SECRET_TEST_HOOK in the compose app's environment
const key = `e2e-setup-${run}`;
const type = `sample.alert.s${run}`; // matched by the prefilled *.alert.*
const hook = await receiver();
hook.failing = false;
const problems = [];

await adminApi('POST', '/api/v1/applications', { key: 'sample', name: 'Sample', clientId: 'sample-producer' }, { allow: [409] });
await adminApi('PUT', `/api/v1/applications/sample/tenants/${testTenant}`);
await producerApi('PUT', '/api/v1/applications/sample/types', { key: type, name: 'E2E route setup', category: 'e2e',
  schema: { type: 'object' }, templates: { webhook: 'passthrough' } });
await adminApi('PUT', tenantPath('allowlist'), { destination: hook.address, ports: [hook.port] });

const browser = await launch();
let inputs = 0;
const input = async step => { inputs++; await step(); };
try {
  const tess = await signIn(browser, 'tess', problems, { path: `/tenants/${testTenant}/integrations` });

  // Screen 1: New channel.
  await tess.getByTestId('integration-new').click();
  await input(async () => {
    await tess.getByTestId('integration-kind').click();
    await tess.getByRole('option', { name: /^webhook\b/ }).click();
  });
  await input(() => tess.getByTestId('integration-key').fill(key));
  await input(() => tess.getByTestId('integration-secret-ref').fill('env:NOTIFICATIONS_SECRET_TEST_HOOK'));
  await input(() => tess.getByTestId('integration-address').fill(hook.url));
  await tess.getByTestId('integration-save').click();
  await tess.getByTestId('route-alerts').waitFor({ timeout: 10000 }).catch(() => {});
  check(await tess.getByTestId('route-alerts').count() === 1, `the channel and its target are made, and offer a route (${tess.url()})`, problems);
  await shot(tess, 'route-setup-channel');

  // Screen 2: New route, filled in; the admin checks it and presses Create.
  await tess.getByTestId('route-alerts').click();
  await tess.getByTestId('route-form').waitFor({ timeout: 10000 }).catch(() => {});
  check(!new URL(tess.url()).search.includes(encodeURIComponent(hook.url)) && !tess.url().includes(hook.url), `the hand-off URL holds no address (${tess.url()})`, problems);
  await tess.getByTestId('route-save').click();
  const routeRow = tess.locator(`[data-testid=route-row][data-key="alerts-to-${key}"]`);
  await routeRow.waitFor({ timeout: 10000 }).catch(() => {});
  check((await routeRow.innerText().catch(() => '')).includes(key), `the route alerts-to-${key} is listed with its target`, problems);
  await shot(tess, 'route-setup-route');

  check(inputs <= 4, `the setup took ${inputs} inputs (at most 4)`, problems);

  // An alert reaches the receiver, signed with the channel's secret.
  await producerApi('POST', tenantPath('notifications'), { type, idempotencyKey: `${type}-1`, data: {} });
  const got = await until(async () => [...hook.received], rs => rs.length > 0, 30);
  const signed = got[0] && got[0].signature === 'v1,' + createHmac('sha256', hookSecret).update(`${got[0].id}.${got[0].timestamp}.${got[0].body}`).digest('base64');
  check(got.length === 1 && signed, `the alert arrived once, signed (${got.length}, ${signed ? 'valid' : 'invalid'} signature)`, problems);
  await close(tess);
} finally {
  await browser.close();
  await adminApi('DELETE', tenantPath(`routes/alerts-to-${key}`), undefined, { allow: [404] }).catch(() => {});
  // Only if the form made it: a PUT creates.
  const made = (await adminApi('GET', tenantPath('integrations')).catch(() => [])).some(i => i.key === key);
  if (made) await adminApi('PUT', tenantPath(`integrations/${key}`), { channel: 'webhook', kind: 'webhook', secretRef: 'env:NOTIFICATIONS_SECRET_TEST_HOOK',
    enabled: false }).catch(() => {});
  await hook.close();
}
await finish(problems);
