// Real HTTPS proxy smoke test using only synthetic accounts and a disposable test DB.
import https from 'node:https';
import { execFileSync, spawn } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { randomUUID } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import assert from 'node:assert/strict';
// Use the same restricted parser as desktop integration, before any side effect.
try {
  execFileSync(process.platform === 'win32' ? 'python' : 'python3',
    [fileURLToPath(new URL('./ci_safety.py', import.meta.url))], { stdio: 'ignore' });
} catch {
  console.error('Disposable database preflight failed; no smoke mutation was attempted.');
  process.exit(1);
}
const scratch = mkdtempSync(join(tmpdir(), 'goldtech-proxy-'));
const certPath = join(scratch, 'cert.pem'), keyPath = join(scratch, 'key.pem');
const binary = resolve('src/Goldtech.Api/bin/Release/net10.0/Goldtech.Api.dll');
let api, proxy;
try {
  execFileSync('openssl', ['req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-keyout', keyPath, '-out', certPath,
    '-days', '1', '-subj', '/CN=localhost', '-addext', 'subjectAltName=DNS:localhost,IP:127.0.0.1'], { stdio: 'ignore' });
  const ca = readFileSync(certPath), key = readFileSync(keyPath);
  const username = `proxy-${randomUUID()}`, password = `Synthetic!${randomUUID()}`;
  execFileSync('dotnet', [binary, '--provision'], { env: { ...process.env, GOLDTECH_PILOT_USERNAME: username,
    GOLDTECH_PILOT_PASSWORD: password, GOLDTECH_PILOT_ROLE: 'Requester' }, stdio: 'ignore' });
  api = spawn('dotnet', [binary, '--urls', 'https://localhost:17444'], { stdio: 'ignore', env: { ...process.env,
    ASPNETCORE_Kestrel__Certificates__Default__Path: certPath, ASPNETCORE_Kestrel__Certificates__Default__KeyPath: keyPath } });
  const jar = new Map();
  function request(port, path, method = 'GET', body, extra = {}) {
    return new Promise((resolveRequest, reject) => {
      const data = body ? JSON.stringify(body) : undefined;
      const req = https.request({ hostname: 'localhost', port, path, method, ca, headers: {
        Origin: 'https://localhost:17443', Cookie: [...jar.values()].join('; '),
        ...(data ? { 'Content-Type': 'application/json', 'Content-Length': Buffer.byteLength(data) } : {}), ...extra
      } }, res => {
        let text = '';
        for (const cookie of res.headers['set-cookie'] ?? []) { const pair = cookie.split(';')[0]; jar.set(pair.split('=')[0], pair); }
        res.on('data', chunk => text += chunk);
        res.on('end', () => resolveRequest({ status: res.statusCode, body: text ? JSON.parse(text) : null }));
      });
      req.on('error', reject); req.end(data);
    });
  }
  let ready = false;
  for (let attempt = 0; attempt < 60; attempt++) {
    try { if ((await request(17444, '/health/ready')).status === 200) { ready = true; break; } } catch { /* startup */ }
    await new Promise(resolveWait => setTimeout(resolveWait, 250));
  }
  assert(ready, 'Backend readiness failed');
  proxy = https.createServer({ key, cert: ca }, (req, res) => {
    // Preserve browser Host and Origin; verify the upstream TLS certificate.
    const upstream = https.request({ hostname: 'localhost', port: 17444, path: req.url, method: req.method, ca,
      headers: req.headers }, response => { res.writeHead(response.statusCode, response.headers); response.pipe(res); });
    upstream.on('error', () => { res.writeHead(502); res.end(); }); req.pipe(upstream);
  });
  await new Promise(resolveListen => proxy.listen(17443, 'localhost', resolveListen));
  assert.equal((await request(17443, '/api/v1/auth/login', 'POST', { username, password, useCookies: true }, { Origin: 'https://untrusted.invalid' })).status, 403);
  assert.equal((await request(17443, '/api/v1/auth/login', 'POST', { username, password, useCookies: true })).status, 200);
  assert(jar.has('__Host-Goldtech'));
  const csrf = await request(17443, '/api/v1/auth/csrf'); assert.equal(csrf.status, 200);
  const body = { title: 'Synthetic proxy ticket', description: 'No real company record' };
  assert.equal((await request(17443, '/api/v1/tickets', 'POST', body, { 'Idempotency-Key': randomUUID() })).status, 400);
  assert.equal((await request(17443, '/api/v1/tickets', 'POST', body, {
    'Idempotency-Key': randomUUID(), 'X-CSRF-TOKEN': csrf.body.token })).status, 201);
  assert.equal((await request(17443, '/api/v1/auth/logout', 'POST', {}, { 'X-CSRF-TOKEN': csrf.body.token })).status, 204);
  assert.equal((await request(17443, '/api/v1/auth/me')).status, 401);
  console.log('PASS same-origin HTTPS proxy: login, JSON CSRF, rejected/accepted write, logout revocation');
} finally {
  if (proxy) await new Promise(resolveClose => proxy.close(resolveClose));
  if (api) { api.kill('SIGTERM'); await new Promise(resolveExit => api.once('exit', resolveExit)); }
  rmSync(scratch, { recursive: true, force: true }); // Only this invocation's generated TLS material.
}
