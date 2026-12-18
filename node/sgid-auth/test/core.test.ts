import { beforeEach, describe, expect, it, vi } from 'vitest';
import {
  SgidApiError,
  SgidLoginError,
  createRedirectGuard,
  createSgidAuth,
  decodeToken,
  extractRoles,
  hasAnyRole,
  isTokenAlive,
} from '../src/index.js';
import { CLIENT_ID, OTHER_ID, clearBrowserState, fakeFetch, makeToken } from './helpers.js';

const API = 'https://api.exemplo.test';
const SGID_LOGIN = 'https://sgid.exemplo.test/';
const SGID_TOKEN = 'https://apis.exemplo.test/api.sgid-dev/api/Colaborador/login/getToken';

beforeEach(clearBrowserState);

describe('token', () => {
  it('lê as claims, inclusive com acentuação', () => {
    const claims = decodeToken(makeToken());

    expect(claims?.Nome).toBe('Ana Conceição');
    expect(claims?.Email).toBe('ana@t2mlab.com');
  });

  it.each(['', 'sem-pontos', 'a.b.c', 'a.eyJ4Ijo.c', `a.${btoa('"texto"')}.c`])(
    'devolve null para token ilegível: %s',
    (token) => {
      expect(decodeToken(token)).toBeNull();
    },
  );

  it('considera vencido o token sem exp ou com exp no passado', () => {
    expect(isTokenAlive(decodeToken(makeToken()))).toBe(true);
    expect(isTokenAlive(decodeToken(makeToken({}, -1)))).toBe(false);
    expect(isTokenAlive(decodeToken(makeToken({ exp: undefined })))).toBe(false);
    expect(isTokenAlive(null)).toBe(false);
  });

  it('extrai só as roles do próprio sistema', () => {
    const sistemas = [`${OTHER_ID}:OUTRO_ADMIN`, `${CLIENT_ID}:A_GESTOR,A_ADMIN`];

    expect(extractRoles(sistemas, CLIENT_ID)).toEqual(['A_GESTOR', 'A_ADMIN']);
  });

  it('aceita Sistemas como texto, quando o usuário tem um sistema só', () => {
    expect(extractRoles(`${CLIENT_ID}:A_ADMIN`, CLIENT_ID)).toEqual(['A_ADMIN']);
  });

  it('ignora espaços, maiúsculas no id, repetições e entradas malformadas', () => {
    const sistemas = [` ${CLIENT_ID.toUpperCase()} : A_ADMIN , A_GESTOR ,`, `${CLIENT_ID}:A_ADMIN`, 'sem-separador', ''];

    expect(extractRoles(sistemas, CLIENT_ID)).toEqual(['A_ADMIN', 'A_GESTOR']);
  });

  it('não casa com nada quando o id ou a claim faltam', () => {
    expect(extractRoles(':A_ADMIN', '')).toEqual([]);
    expect(extractRoles(undefined, CLIENT_ID)).toEqual([]);
  });

  it('hasAnyRole exige pelo menos uma das roles', () => {
    const user = { roles: ['A_GESTOR'] };

    expect(hasAnyRole(user, 'A_ADMIN', 'A_GESTOR')).toBe(true);
    expect(hasAnyRole(user, 'A_ADMIN')).toBe(false);
    expect(hasAnyRole(null, 'A_ADMIN')).toBe(false);
  });
});

describe('configuração', () => {
  it('diz qual campo falta', () => {
    expect(() => createSgidAuth({ mode: 'server' } as never)).toThrow("'apiBaseUrl'");
    expect(() =>
      createSgidAuth({ mode: 'legacy', clientId: CLIENT_ID, clientSecret: '', loginUrl: SGID_LOGIN, tokenUrl: SGID_TOKEN }),
    ).toThrow("'clientSecret'");
  });

  it('apiBaseUrl vazio usa caminhos relativos', async () => {
    const backend = fakeFetch({ '/api/auth/me': { json: { name: 'Ana', email: 'a@t2mlab.com', roles: [] } } });
    const redirect = vi.fn();
    const auth = createSgidAuth({ mode: 'server', apiBaseUrl: '', fetch: backend.fetchFn, redirect });

    await auth.getUser();
    auth.signIn();

    expect(backend.calls[0]?.url).toBe('/api/auth/me');
    expect(redirect).toHaveBeenCalledWith('/api/auth/login');
  });

  it('recusa modo desconhecido', () => {
    expect(() => createSgidAuth({ mode: 'outro' } as never)).toThrow("'mode'");
  });
});

describe('modo servidor', () => {
  const me = { name: 'Ana', email: 'ana@t2mlab.com', roles: ['INTRANET_ADMIN'], isAdmin: true };

  const setup = (routes: Parameters<typeof fakeFetch>[0]) => {
    const backend = fakeFetch(routes);
    const redirect = vi.fn();
    const auth = createSgidAuth({ mode: 'server', apiBaseUrl: `${API}/`, fetch: backend.fetchFn, redirect });

    return { auth, backend, redirect };
  };

  it('getUser devolve o usuário, com os campos extras da API, enviando o cookie', async () => {
    const { auth, backend } = setup({ [`${API}/api/auth/me`]: { json: me } });

    expect(await auth.getUser()).toEqual(me);
    expect(backend.calls[0]?.credentials).toBe('include');
  });

  it('getUser devolve null em 401', async () => {
    const { auth } = setup({ [`${API}/api/auth/me`]: { status: 401, json: { titulo: 'Acesso não autorizado' } } });

    expect(await auth.getUser()).toBeNull();
  });

  it('getUser lança nos demais erros', async () => {
    const { auth } = setup({ [`${API}/api/auth/me`]: { status: 503, text: 'fora do ar' } });

    await expect(auth.getUser()).rejects.toMatchObject({ name: 'SgidApiError', status: 503, body: null });
  });

  it('getUser lança em falha de rede', async () => {
    const { auth } = setup({ [`${API}/api/auth/me`]: new TypeError('Failed to fetch') });

    await expect(auth.getUser()).rejects.toThrow('Failed to fetch');
  });

  it('signIn envia o navegador para o login da API', () => {
    const { auth, redirect } = setup({});

    auth.signIn();

    expect(redirect).toHaveBeenCalledWith(`${API}/api/auth/login`);
  });

  it('completeLogin repassa código e state, sem pedir token antiforgery', async () => {
    const { auth, backend } = setup({ [`POST ${API}/api/auth/callback`]: { status: 204 } });

    await auth.completeLogin('?code=abc-123&state=xyz');

    expect(backend.calls).toHaveLength(1);
    expect(backend.calls[0]).toMatchObject({
      method: 'POST',
      body: { code: 'abc-123', state: 'xyz' },
      credentials: 'include',
    });
    expect(backend.calls[0]?.headers['Content-Type']).toBe('application/json');
  });

  it.each(['', '?code=abc', '?state=xyz'])('completeLogin recusa retorno incompleto: "%s"', async (search) => {
    const { auth, backend } = setup({});

    await expect(auth.completeLogin(search)).rejects.toBeInstanceOf(SgidLoginError);
    expect(backend.calls).toHaveLength(0);
  });

  it('completeLogin propaga a mensagem da API', async () => {
    const { auth } = setup({
      [`POST ${API}/api/auth/callback`]: {
        status: 400,
        json: { detalhes: 'Sessão de login inválida ou expirada. Tente novamente.' },
      },
    });

    await expect(auth.completeLogin('?code=a&state=b')).rejects.toThrow('Sessão de login inválida');
  });

  it('GET não leva token antiforgery', async () => {
    const { auth, backend } = setup({ [`${API}/api/itens`]: { json: [1, 2] } });

    expect(await auth.request('/api/itens')).toEqual([1, 2]);
    expect(backend.calls).toHaveLength(1);
  });

  it('mutação leva o token antiforgery, pedido uma vez só', async () => {
    const { auth, backend } = setup({
      [`${API}/api/antiforgery/token`]: { json: { token: 't-1', headerName: 'X-XSRF-TOKEN' } },
      [`POST ${API}/api/itens`]: { json: { id: 7 } },
      [`DELETE ${API}/api/itens/7`]: { status: 204 },
    });

    const [created] = await Promise.all([
      auth.request<{ id: number }>('/api/itens', { method: 'POST', body: { nome: 'x' } }),
      auth.request('/api/itens/7', { method: 'DELETE' }),
    ]);

    expect(created).toEqual({ id: 7 });
    expect(backend.to(`${API}/api/antiforgery/token`)).toHaveLength(1);
    expect(backend.to(`${API}/api/itens`)[0]?.headers['X-XSRF-TOKEN']).toBe('t-1');
    expect(backend.to(`${API}/api/itens/7`)[0]?.headers['X-XSRF-TOKEN']).toBe('t-1');
  });

  it('token antiforgery recusado é renovado e a chamada repetida uma vez', async () => {
    let issued = 0;
    const { auth, backend } = setup({
      [`${API}/api/antiforgery/token`]: () => ({ json: { token: `t-${++issued}`, headerName: 'X-XSRF-TOKEN' } }),
      [`POST ${API}/api/itens`]: (call) =>
        call.headers['X-XSRF-TOKEN'] === 't-1'
          ? { status: 400, json: { tipo: 'Antiforgery', detalhes: 'Token antiforgery ausente ou inválido.' } }
          : { json: { ok: true } },
    });

    expect(await auth.request('/api/itens', { method: 'POST', body: {} })).toEqual({ ok: true });
    expect(backend.to(`${API}/api/itens`).map((call) => call.headers['X-XSRF-TOKEN'])).toEqual(['t-1', 't-2']);
  });

  it('400 que não é de antiforgery não é repetido', async () => {
    const { auth, backend } = setup({
      [`${API}/api/antiforgery/token`]: { json: { token: 't-1', headerName: 'X-XSRF-TOKEN' } },
      [`POST ${API}/api/itens`]: { status: 400, json: { tipo: 'Validação', detalhes: 'Nome obrigatório.' } },
    });

    await expect(auth.request('/api/itens', { method: 'POST', body: {} })).rejects.toThrow('Nome obrigatório.');
    expect(backend.to(`${API}/api/itens`)).toHaveLength(1);
  });

  it('falha ao buscar o token antiforgery não fica em cache', async () => {
    let fail = true;
    const { auth } = setup({
      [`${API}/api/antiforgery/token`]: () =>
        fail ? { status: 401, json: {} } : { json: { token: 't-1', headerName: 'X-XSRF-TOKEN' } },
    });

    await expect(auth.antiforgeryHeaders()).rejects.toBeInstanceOf(SgidApiError);
    fail = false;

    expect(await auth.antiforgeryHeaders()).toEqual({ 'X-XSRF-TOKEN': 't-1' });
  });

  it('signOut chama o logout com antiforgery e descarta o token em cache', async () => {
    const { auth, backend } = setup({
      [`${API}/api/antiforgery/token`]: { json: { token: 't-1', headerName: 'X-XSRF-TOKEN' } },
      [`POST ${API}/api/auth/logout`]: { status: 204 },
    });

    await auth.signOut();
    await auth.antiforgeryHeaders();

    expect(backend.to(`${API}/api/auth/logout`)[0]?.headers['X-XSRF-TOKEN']).toBe('t-1');
    expect(backend.to(`${API}/api/antiforgery/token`)).toHaveLength(2);
  });

  it('aceita rotas movidas', async () => {
    const backend = fakeFetch({ [`${API}/conta/me`]: { json: me } });
    const redirect = vi.fn();
    const auth = createSgidAuth({ mode: 'server', apiBaseUrl: API, routePrefix: '/conta/', fetch: backend.fetchFn, redirect });

    await auth.getUser();
    auth.signIn();

    expect(redirect).toHaveBeenCalledWith(`${API}/conta/login`);
  });

  it('corpo FormData segue sem virar JSON', async () => {
    const { auth, backend } = setup({ [`POST ${API}/api/upload`]: { status: 204 } });
    const form = new FormData();
    form.append('arquivo', 'conteúdo');

    await auth.request('/api/upload', { method: 'POST', body: form, antiforgery: false });

    expect(backend.calls[0]?.headers['Content-Type']).toBeUndefined();
  });
});

describe('modo legado', () => {
  const setup = (routes: Parameters<typeof fakeFetch>[0] = {}, extra: { cookieDomain?: string } = {}) => {
    const backend = fakeFetch(routes);
    const redirect = vi.fn();
    const auth = createSgidAuth({
      mode: 'legacy',
      clientId: CLIENT_ID,
      clientSecret: 'segredo',
      loginUrl: SGID_LOGIN,
      tokenUrl: SGID_TOKEN,
      apiBaseUrl: API,
      fetch: backend.fetchFn,
      redirect,
      ...extra,
    });

    return { auth, backend, redirect };
  };

  const startLogin = (auth: ReturnType<typeof setup>['auth'], redirect: ReturnType<typeof vi.fn>) => {
    auth.signIn();
    return new URL(redirect.mock.calls[0]?.[0] as string).searchParams.get('state') as string;
  };

  it('signIn redireciona com client_id, state aleatório e response_type', () => {
    const { auth, redirect } = setup();

    auth.signIn();
    auth.signIn();

    const first = new URL(redirect.mock.calls[0]?.[0] as string);
    const second = new URL(redirect.mock.calls[1]?.[0] as string);

    expect(first.origin + first.pathname).toBe(SGID_LOGIN);
    expect(first.searchParams.get('client_id')).toBe(CLIENT_ID);
    expect(first.searchParams.get('response_type')).toBe('code');
    expect(first.searchParams.get('state')).toMatch(/^[0-9a-f]{64}$/);
    expect(second.searchParams.get('state')).not.toBe(first.searchParams.get('state'));
    expect(sessionStorage.getItem('oauth_state')).toBe(second.searchParams.get('state'));
  });

  it('completeLogin troca o código e grava o cookie', async () => {
    const token = makeToken();
    const { auth, backend, redirect } = setup({ [`POST ${SGID_TOKEN}`]: { json: { accessToken: token } } });
    const state = startLogin(auth, redirect);

    await auth.completeLogin(`?code=abc-123&state=${state}`);

    expect(backend.calls[0]?.body).toEqual({ clientId: CLIENT_ID, clientSecret: 'segredo', accessCode: 'abc-123' });
    expect(auth.getToken()).toBe(token);
    expect(sessionStorage.getItem('oauth_state')).toBeNull();
  });

  it.each([
    ['state diferente do guardado', (state: string) => `?code=abc&state=${state}x`],
    ['sem state', () => '?code=abc'],
  ])('completeLogin recusa %s, sem chamar o SGId', async (_, search) => {
    const { auth, backend, redirect } = setup();
    const state = startLogin(auth, redirect);

    await expect(auth.completeLogin(search(state))).rejects.toThrow('Sessão de login inválida');
    expect(backend.calls).toHaveLength(0);
    expect(auth.getToken()).toBeNull();
  });

  it('completeLogin recusa quando o login não começou nesta aba', async () => {
    const { auth, backend } = setup();

    await expect(auth.completeLogin('?code=abc&state=qualquer')).rejects.toBeInstanceOf(SgidLoginError);
    expect(backend.calls).toHaveLength(0);
  });

  it('o state é de uso único', async () => {
    const { auth, backend, redirect } = setup({ [`POST ${SGID_TOKEN}`]: { status: 404, text: '' } });
    const state = startLogin(auth, redirect);

    await expect(auth.completeLogin(`?code=abc&state=${state}`)).rejects.toBeInstanceOf(SgidLoginError);
    await expect(auth.completeLogin(`?code=abc&state=${state}`)).rejects.toThrow('Sessão de login inválida');
    expect(backend.calls).toHaveLength(1);
  });

  it.each([{ json: {} }, { json: { accessToken: 'ilegível' } }, { json: { accessToken: makeToken({}, -10) } }])(
    'completeLogin não grava sessão com resposta inútil do SGId',
    async (reply) => {
      const { auth, redirect } = setup({ [`POST ${SGID_TOKEN}`]: reply });
      const state = startLogin(auth, redirect);

      await expect(auth.completeLogin(`?code=abc&state=${state}`)).rejects.toBeInstanceOf(SgidLoginError);
      expect(auth.getToken()).toBeNull();
    },
  );

  it('getUser monta o usuário a partir do cookie', async () => {
    const { auth, redirect } = setup({
      [`POST ${SGID_TOKEN}`]: { json: { accessToken: makeToken({ Sistemas: [`${OTHER_ID}:X`, `${CLIENT_ID}:TESTE_GESTOR`] }) } },
    });
    await auth.completeLogin(`?code=abc&state=${startLogin(auth, redirect)}`);

    expect(await auth.getUser()).toEqual({
      name: 'Ana Conceição',
      email: 'ana@t2mlab.com',
      roles: ['TESTE_GESTOR'],
      matricula: '0088-000129',
    });
  });

  it('sem cookie não há usuário', async () => {
    const { auth } = setup();

    expect(await auth.getUser()).toBeNull();
    expect(auth.getToken()).toBeNull();
  });

  it('token vencido no cookie é apagado', async () => {
    const { auth } = setup();
    document.cookie = `authToken=${makeToken({}, -5)}; path=/`;

    expect(await auth.getUser()).toBeNull();
    expect(document.cookie).not.toContain('authToken');
  });

  it('request envia o Bearer e não envia cookies', async () => {
    const token = makeToken();
    const { auth, backend } = setup({ [`${API}/api/itens`]: { json: [] } });
    document.cookie = `authToken=${token}; path=/`;

    await auth.request('/api/itens');

    expect(backend.calls[0]?.headers.Authorization).toBe(`Bearer ${token}`);
    expect(backend.calls[0]?.credentials).toBeUndefined();
  });

  it('401 da API encerra a sessão local', async () => {
    const { auth } = setup({ [`${API}/api/itens`]: { status: 401, json: {} } });
    document.cookie = `authToken=${makeToken()}; path=/`;

    await expect(auth.request('/api/itens')).rejects.toMatchObject({ status: 401 });
    expect(auth.getToken()).toBeNull();
  });

  it('signOut apaga o cookie', async () => {
    const { auth } = setup();
    document.cookie = `authToken=${makeToken()}; path=/`;

    await auth.signOut();

    expect(document.cookie).not.toContain('authToken');
  });

  it('o cookie leva path, SameSite, Secure e o domínio configurado', async () => {
    const written: string[] = [];
    const setter = vi.spyOn(document, 'cookie', 'set').mockImplementation((value) => {
      written.push(value);
    });
    const exp = Math.floor(Date.now() / 1000) + 1800;
    const { auth, redirect } = setup(
      { [`POST ${SGID_TOKEN}`]: { json: { accessToken: makeToken({ exp }) } } },
      { cookieDomain: '.exemplo.test' },
    );

    await auth.completeLogin(`?code=abc&state=${startLogin(auth, redirect)}`);
    await auth.signOut();
    setter.mockRestore();

    const [created, deletedDomain, deletedHost] = written;
    expect(created).toContain('path=/');
    expect(created).toContain('SameSite=Lax');
    expect(created).toContain('Secure');
    expect(created).toContain('domain=.exemplo.test');
    expect(created).toContain(`expires=${new Date(exp * 1000).toUTCString()}`);

    // O logout apaga as duas variantes: a do domínio e a presa ao host.
    expect(deletedDomain).toContain('domain=.exemplo.test');
    expect(deletedHost).not.toContain('domain=');
    expect(deletedHost).toContain(`expires=${new Date(0).toUTCString()}`);
  });
});

describe('trava de redirecionamento', () => {
  it('lembra a tentativa até ser limpa', () => {
    const guard = createRedirectGuard('teste');

    expect(guard.tried()).toBe(false);
    guard.mark();
    expect(guard.tried()).toBe(true);
    guard.clear();
    expect(guard.tried()).toBe(false);
  });

  it('vence depois da janela', () => {
    let agora = 1_000_000;
    const guard = createRedirectGuard('teste', 60_000, () => agora);

    guard.mark();
    agora += 59_999;
    expect(guard.tried()).toBe(true);
    agora += 1;
    expect(guard.tried()).toBe(false);
  });

  it('ignora valor ilegível ou do formato antigo', () => {
    const guard = createRedirectGuard('teste');

    for (const valor of ['1', 'abc', '', '-5']) {
      sessionStorage.setItem('teste', valor);
      expect(guard.tried()).toBe(false);
    }
  });

  it('marca com data no futuro não conta (relógio ajustado)', () => {
    let agora = 1_000_000;
    const guard = createRedirectGuard('teste', 60_000, () => agora);

    guard.mark();
    agora -= 5_000;
    expect(guard.tried()).toBe(false);
  });
});
