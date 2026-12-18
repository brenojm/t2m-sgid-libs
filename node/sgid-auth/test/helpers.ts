export const CLIENT_ID = 'ec2f49bf-b05a-4ca7-aca6-e60126b2a208';
export const OTHER_ID = '11111111-2222-3333-4444-555555555555';

const base64Url = (value: string) =>
  btoa(String.fromCharCode(...new TextEncoder().encode(value)))
    .replace(/\+/g, '-')
    .replace(/\//g, '_')
    .replace(/=+$/, '');

/** Token no formato do SGId. A assinatura é fictícia: o frontend não a confere. */
export function makeToken(claims: Record<string, unknown> = {}, expiresInSeconds = 3600): string {
  const payload = {
    UsuarioId: '42',
    Nome: 'Ana Conceição',
    Email: 'ana@t2mlab.com',
    Matricula: '0088-000129',
    Sistemas: `${CLIENT_ID}:TESTE_ADMIN,TESTE_GESTOR`,
    exp: Math.floor(Date.now() / 1000) + expiresInSeconds,
    ...claims,
  };

  return `${base64Url('{"alg":"RS256","typ":"JWT"}')}.${base64Url(JSON.stringify(payload))}.assinatura`;
}

export interface Call {
  method: string;
  url: string;
  headers: Record<string, string>;
  body: unknown;
  credentials: RequestCredentials | undefined;
}

type Reply = { status?: number; json?: unknown; text?: string } | Error;
type Handler = (call: Call) => Reply;

/** `fetch` de mentira: responde por rota e guarda o que recebeu. */
export function fakeFetch(routes: Record<string, Handler | Reply>) {
  const calls: Call[] = [];

  const fetchFn: typeof fetch = async (input, init) => {
    const url = String(input);
    const method = (init?.method ?? 'GET').toUpperCase();
    const rawBody = typeof init?.body === 'string' ? init.body : undefined;

    let body: unknown = rawBody;
    try {
      body = rawBody === undefined ? undefined : JSON.parse(rawBody);
    } catch {
      // Corpo que não é JSON fica como texto.
    }

    const call: Call = {
      method,
      url,
      headers: { ...(init?.headers as Record<string, string> | undefined) },
      body,
      credentials: init?.credentials,
    };
    calls.push(call);

    const route = routes[`${method} ${url}`] ?? routes[url];
    if (route === undefined) throw new Error(`rota não prevista no teste: ${method} ${url}`);

    const reply = typeof route === 'function' ? route(call) : route;
    if (reply instanceof Error) throw reply;

    const status = reply.status ?? 200;
    const content = reply.json !== undefined ? JSON.stringify(reply.json) : (reply.text ?? null);

    return new Response(status === 204 ? null : content, {
      status,
      headers: reply.json !== undefined ? { 'Content-Type': 'application/json' } : undefined,
    });
  };

  return { fetchFn, calls, to: (url: string) => calls.filter((call) => call.url === url) };
}

export function clearBrowserState(): void {
  sessionStorage.clear();

  for (const part of document.cookie.split(';')) {
    const name = part.split('=')[0]?.trim();
    if (name) document.cookie = `${name}=; path=/; expires=${new Date(0).toUTCString()}`;
  }
}
