// Uses the existing web Playwright dependency; credentials stay in process memory.
import { createRequire } from 'node:module';
import { readFile } from 'node:fs/promises';
import { X509Certificate, createHash } from 'node:crypto';
import tls from 'node:tls';
import assert from 'node:assert/strict';
const require = createRequire(new URL('../../apps/web/package.json', import.meta.url));
const { chromium } = require('playwright');
const origin = process.env.STAGING_BROWSER_ORIGIN ?? 'https://localhost:3000';
const url = new URL(origin);
assert.equal(url.protocol, 'https:');
assert.equal(url.hostname, 'localhost');
const ca = await readFile(process.env.STAGING_BROWSER_CA);
// Authenticate the local certificate with the supplied CA, then pin that leaf key in Chromium.
const leaf = await new Promise((resolve, reject) => {
  const socket = tls.connect({host: url.hostname, port: Number(url.port || 443), servername: url.hostname, ca}, () => {
    resolve(socket.getPeerCertificate().raw); socket.end();
  });
  socket.setTimeout(10000, () => socket.destroy(new Error('TLS connection timed out')));
  socket.on('error', reject);
});
const key = new X509Certificate(leaf).publicKey.export({type: 'spki', format: 'der'});
const pin = createHash('sha256').update(key).digest('base64');
const browser = await chromium.launch({headless: true, executablePath: process.env.STAGING_BROWSER_EXECUTABLE, args: [`--ignore-certificate-errors-spki-list=${pin}`]});
try {
  const context = await browser.newContext(); // No blanket ignoreHTTPSErrors.
  const page = await context.newPage();
  await page.goto(origin);
  await page.locator('#auth-username').fill(process.env.GOLDTECH_PILOT_USERNAME);
  await page.locator('#auth-password').fill(process.env.GOLDTECH_PILOT_PASSWORD);
  const login = page.waitForResponse(r => r.url().endsWith('/api/v1/auth/login') && r.request().method() === 'POST');
  await page.locator('button[type=submit]').click();
  assert.equal((await login).status(), 200);
  await page.reload();
  assert.equal(await page.evaluate(async () => (await fetch('/api/v1/auth/me')).status), 200);
  const cookie = (await context.cookies()).find(c => c.name === '__Host-Goldtech');
  assert(cookie?.secure && cookie.httpOnly && cookie.sameSite === 'Strict');
  await page.goto(`${origin}/tickets/new`);
  await page.locator('#ticket-title-input').fill('Synthetic browser staging smoke');
  await page.locator('#ticket-desc-input').fill('Synthetic browser verification only. No repair or test result claimed.');
  const created = page.waitForResponse(r => r.url().endsWith('/api/v1/tickets') && r.request().method() === 'POST');
  await page.locator('button[type=submit]').click();
  assert.equal((await created).status(), 201);
  const result = await page.evaluate(async () => {
    const csrf = await (await fetch('/api/v1/auth/csrf')).json();
    const noCsrf = await fetch('/api/v1/auth/logout', {method: 'POST'});
    const logout = await fetch('/api/v1/auth/logout', {method: 'POST', headers: {'X-CSRF-TOKEN': csrf.token}});
    const me = await fetch('/api/v1/auth/me');
    return [noCsrf.status, logout.status, me.status];
  });
  assert.deepEqual(result, [400, 204, 401]);
  console.log('PASS Chromium UI login, cookie flags, reload restoration, UI ticket creation, CSRF rejection and logout revocation; CA-validated leaf key pinned');
} finally { await browser.close(); }
