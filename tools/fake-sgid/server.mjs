// SGId e DataCore falsos para testar o login e o SSO localmente, sem credenciais reais.
//
// Reproduz o contrato do SGId real:
//   GET  /                                  tela de login (escolha do usuário)
//   GET  /authorize?client_id&state&user    emite o código e volta para a ReturnUrl
//   POST /api/Colaborador/login/getToken    troca o código pelo token (JSON)
//   POST /api/token                         client_credentials (form-urlencoded)
//   GET  /api/v1/integracoes/usuarios?role= e-mails por role (M2M)
// e o mínimo do DataCore:
//   GET  /datacore/api/v1/integracoes/usuarios | clientes | cargos
//
// Tokens: RS256, sem iss/aud, claims UsuarioId, Matricula, Email, Nome e Sistemas.
//
// Diagnóstico:
//   GET  /__stats       contadores (telas de login, códigos, trocas, tokens M2M)
//   POST /__stats/reset zera os contadores
//   POST /__fail        { "exchange": 500 } faz a próxima troca falhar com esse status
//
// Uso: node server.mjs   (porta 5300; config em config.json; chaves em .keys/)

import { createServer } from 'node:http';
import { createPrivateKey, createPublicKey, generateKeyPairSync, randomUUID, sign, verify } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const config = JSON.parse(readFileSync(join(here, 'config.json'), 'utf8'));
const port = Number(process.env.PORT ?? config.port ?? 5300);

// ---------------------------------------------------------------- chaves

const keyDir = join(here, '.keys');
const privatePath = join(keyDir, 'private.pem');

if (!existsSync(privatePath)) {
  mkdirSync(keyDir, { recursive: true });
  const { privateKey } = generateKeyPairSync('rsa', { modulusLength: 2048 });
  writeFileSync(privatePath, privateKey.export({ type: 'pkcs8', format: 'pem' }));
}

const privateKey = createPrivateKey(readFileSync(privatePath));
const publicKey = createPublicKey(privateKey);
const publicKeyBase64 = publicKey.export({ type: 'spki', format: 'der' }).toString('base64');
writeFileSync(join(keyDir, 'public.b64'), publicKeyBase64);

// ---------------------------------------------------------------- JWT

const b64url = (buffer) => Buffer.from(buffer).toString('base64url');

function issueToken(claims, ttlSeconds) {
  const now = Math.floor(Date.now() / 1000);
  const payload = { ...claims, nbf: now - 5, exp: now + ttlSeconds, iat: now };
  const head = b64url(JSON.stringify({ alg: 'RS256', typ: 'JWT' }));
  const body = b64url(JSON.stringify(payload));
  const signature = sign('sha256', Buffer.from(`${head}.${body}`), privateKey);
  return `${head}.${body}.${b64url(signature)}`;
}

function readToken(authorization) {
  const token = /^Bearer (.+)$/i.exec(authorization ?? '')?.[1];
  if (!token) return null;

  const [head, body, signature] = token.split('.');
  if (!signature) return null;

  const valid = verify('sha256', Buffer.from(`${head}.${body}`), publicKey, Buffer.from(signature, 'base64url'));
  if (!valid) return null;

  const claims = JSON.parse(Buffer.from(body, 'base64url').toString('utf8'));
  return claims.exp * 1000 > Date.now() ? claims : null;
}

/** Uma claim por sistema; com um sistema só vira texto, como o handler do .NET faz. */
function sistemas(rolesBySystem) {
  const entries = Object.entries(rolesBySystem)
    .filter(([, roles]) => roles.length > 0)
    .map(([clientId, roles]) => `${clientId}:${roles.join(',')}`);
  return entries.length === 1 ? entries[0] : entries;
}

function rolesOf(user) {
  const result = {};
  for (const [systemName, roles] of Object.entries(user.roles)) {
    const client = Object.values(config.clients).find((c) => c.name === systemName);
    if (client) result[client.id] = roles;
  }
  return result;
}

// ---------------------------------------------------------------- estado

const codes = new Map(); // código -> { token, expiresAt }
const stats = { loginPage: 0, codesIssued: 0, exchanges: 0, exchangeFailures: 0, clientTokens: 0, dataCoreCalls: 0 };
let failNextExchange = null;

const clientById = (id) => Object.values(config.clients).find((c) => c.id.toLowerCase() === String(id ?? '').toLowerCase());

// ---------------------------------------------------------------- HTTP

const send = (res, status, body, headers = {}) => {
  const isJson = typeof body !== 'string';
  res.writeHead(status, {
    'Content-Type': isJson ? 'application/json; charset=utf-8' : 'text/html; charset=utf-8',
    'Cache-Control': 'no-store',
    ...headers,
  });
  res.end(isJson ? JSON.stringify(body) : body);
};

const readBody = (req) =>
  new Promise((resolve) => {
    let data = '';
    req.on('data', (chunk) => (data += chunk));
    req.on('end', () => resolve(data));
  });

const escapeHtml = (value) =>
  String(value).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);

function loginPage(url) {
  const clientId = url.searchParams.get('client_id');
  const state = url.searchParams.get('state') ?? '';
  const client = clientById(clientId);

  if (!client) return `<h1>SGId (teste)</h1><p>client_id desconhecido: ${escapeHtml(clientId)}</p>`;

  const links = Object.entries(config.users)
    .map(([key, user]) => {
      const href = `/authorize?client_id=${encodeURIComponent(client.id)}&state=${encodeURIComponent(state)}&user=${key}`;
      const systems = Object.entries(user.roles).map(([s, r]) => `${s}: ${r.join(', ') || '—'}`).join(' · ');
      return `<li><a id="entrar-${key}" href="${href}">Entrar como ${escapeHtml(user.nome)}</a><br><small>${escapeHtml(systems)}</small></li>`;
    })
    .join('');

  return `<!doctype html><meta charset="utf-8"><title>SGId (teste)</title>
<style>body{font-family:sans-serif;max-width:640px;margin:40px auto}li{margin:12px 0}</style>
<h1>SGId de teste</h1><p>Sistema: <b>${escapeHtml(client.name)}</b></p>
<p>Validade do token: <a href="?${escapeHtml(url.searchParams.toString())}&ttl=60">60 s</a> (padrão ${config.tokenTtlSeconds} s, use ttl=)</p>
<ul>${links}</ul>`;
}

async function handle(req, res) {
  const url = new URL(req.url, `http://${req.headers.host}`);
  const route = `${req.method} ${url.pathname}`;

  // CORS: no modo legado o navegador troca o código direto com o SGId, como o SGA faz hoje.
  if (req.headers.origin) {
    res.setHeader('Access-Control-Allow-Origin', req.headers.origin);
    res.setHeader('Vary', 'Origin');
  }

  if (req.method === 'OPTIONS') {
    res.writeHead(204, {
      'Access-Control-Allow-Methods': 'GET, POST',
      'Access-Control-Allow-Headers': req.headers['access-control-request-headers'] ?? 'content-type',
      'Access-Control-Max-Age': '600',
    });
    return res.end();
  }

  if (route === 'GET /' || route === 'GET /login') {
    stats.loginPage++;
    return send(res, 200, loginPage(url));
  }

  if (route === 'GET /authorize') {
    const client = clientById(url.searchParams.get('client_id'));
    const user = config.users[url.searchParams.get('user')];
    if (!client || !user) return send(res, 400, '<p>cliente ou usuário inválido</p>');

    const ttl = Number(url.searchParams.get('ttl') ?? config.tokenTtlSeconds);
    const token = issueToken(
      {
        UsuarioId: String(user.id),
        Matricula: user.matricula,
        Email: user.email,
        Nome: user.nome,
        Sistemas: sistemas(rolesOf(user)),
      },
      ttl,
    );

    const code = randomUUID();
    codes.set(code, { token, expiresAt: Date.now() + 5 * 60_000 });
    stats.codesIssued++;

    const target = new URL(client.returnUrl);
    target.searchParams.set('code', code);
    target.searchParams.set('state', url.searchParams.get('state') ?? '');
    return send(res, 302, '', { Location: target.toString() });
  }

  if (route === 'POST /api/Colaborador/login/getToken') {
    stats.exchanges++;
    const body = JSON.parse((await readBody(req)) || '{}');

    if (failNextExchange) {
      const status = failNextExchange;
      failNextExchange = null;
      stats.exchangeFailures++;
      return send(res, status, 'Erro interno');
    }

    const client = clientById(body.clientId);
    if (!client || client.secret !== body.clientSecret) return send(res, 401, 'Credenciais inválidas.');

    const entry = codes.get(body.accessCode);
    codes.delete(body.accessCode); // uso único
    if (!entry || entry.expiresAt < Date.now()) return send(res, 404, 'Nenhum token encontrado com este código de autorização.');

    return send(res, 200, { accessToken: entry.token });
  }

  if (route === 'POST /api/token') {
    const form = new URLSearchParams(await readBody(req));
    if (form.get('grant_type') !== 'client_credentials') return send(res, 400, { error: 'unsupported_grant_type' });

    const client = clientById(form.get('client_id'));
    if (!client || client.secret !== form.get('client_secret')) return send(res, 401, { error: 'invalid_client' });

    stats.clientTokens++;
    const ttl = config.clientTokenTtlSeconds;
    const grants = {};
    for (const [systemName, roles] of Object.entries(client.grants ?? {})) {
      const provider = Object.values(config.clients).find((c) => c.name === systemName);
      if (provider) grants[provider.id] = roles;
    }

    const access_token = issueToken(
      { sub: client.id, client_id: client.id, Nome: client.name, token_use: 'client', Sistemas: sistemas(grants) },
      ttl,
    );
    return send(res, 200, { access_token, token_type: 'Bearer', expires_in: ttl });
  }

  if (url.pathname.startsWith('/datacore/api/v1/integracoes/') || route === 'GET /api/v1/integracoes/usuarios') {
    const isDataCore = url.pathname.startsWith('/datacore/');
    const providerId = isDataCore ? config.clients.datacore.id : config.clients.sgid.id;
    const resource = url.pathname.replace('/datacore/api/v1/integracoes/', '');
    const required = isDataCore
      ? { usuarios: 'DATACORE_SYS_USUARIOS_READ', clientes: 'DATACORE_SYS_CLIENTES_READ', cargos: 'DATACORE_SYS_CARGOS_READ' }[resource]
      : 'SGID_SYS_USUARIOS_READ';

    if (!required) return send(res, 403, {}); // como a FallbackPolicy do DataCore

    stats.dataCoreCalls++;
    const claims = readToken(req.headers.authorization);
    if (!claims) return send(res, 401, {});

    const entries = [claims.Sistemas ?? []].flat();
    const roles = entries
      .filter((e) => e.toLowerCase().startsWith(`${providerId.toLowerCase()}:`))
      .flatMap((e) => e.split(':')[1].split(','));
    if (!roles.includes(required)) return send(res, 403, {});

    if (!isDataCore) {
      const role = url.searchParams.get('role');
      return send(res, 200, Object.values(config.users).filter((u) => Object.values(u.roles).flat().includes(role)).map((u) => u.email));
    }

    return send(res, 200, config.dataCore[resource]);
  }

  if (route === 'GET /__stats') return send(res, 200, { ...stats, publicKey: publicKeyBase64 });

  if (route === 'POST /__stats/reset') {
    for (const key of Object.keys(stats)) stats[key] = 0;
    return send(res, 204, '');
  }

  if (route === 'POST /__fail') {
    failNextExchange = JSON.parse((await readBody(req)) || '{}').exchange ?? null;
    return send(res, 204, '');
  }

  return send(res, 404, { error: 'not_found', route });
}

createServer((req, res) =>
  handle(req, res).catch((error) => {
    console.error(error);
    send(res, 500, { error: String(error) });
  }),
).listen(port, () => {
  console.log(`SGId de teste em http://localhost:${port}`);
  console.log(`Chave pública (SGId:PublicKey): ${publicKeyBase64.slice(0, 24)}... (completa em .keys/public.b64)`);
});
