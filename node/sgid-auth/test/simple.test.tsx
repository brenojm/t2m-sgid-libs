import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { createSgidAuth, withSgid, type SgidAuth, type SgidUser } from '../src/index.js';
import { RequireAuth, SgidAuthMockProvider, SgidAuthProvider, SgidCallback, useSgidAuth } from '../src/react/index.js';
import { clearBrowserState } from './helpers.js';

const ana: SgidUser = { name: 'Ana', email: 'ana@t2mlab.com', roles: ['TESTE_GESTOR'] };

function fakeAuth(overrides: Partial<SgidAuth> = {}): SgidAuth {
  return {
    mode: 'server',
    getUser: vi.fn(async () => ana),
    signIn: vi.fn(),
    completeLogin: vi.fn(async () => undefined),
    signOut: vi.fn(async () => undefined),
    request: vi.fn(async () => undefined) as SgidAuth['request'],
    ...overrides,
  };
}

beforeEach(() => {
  clearBrowserState();
  window.history.replaceState(null, '', '/');
});
afterEach(cleanup);

describe('uso mínimo', () => {
  it('createSgidAuth sem mode usa o modo servidor', () => {
    expect(createSgidAuth({ apiBaseUrl: '' }).mode).toBe('server');
  });

  it('telas padrão: carregando e sem permissão, sem configurar nada', async () => {
    render(
      <SgidAuthProvider auth={fakeAuth()}>
        <RequireAuth roles="TESTE_ADMIN">
          <p>conteúdo</p>
        </RequireAuth>
      </SgidAuthProvider>,
    );

    expect(screen.getByText('Carregando…')).toBeTruthy();
    expect(await screen.findByText('Acesso não permitido')).toBeTruthy();
  });

  it('tela de erro padrão tem "Tentar novamente", que volta ao SGId', async () => {
    const auth = fakeAuth({
      getUser: async () => {
        throw new Error('API fora do ar');
      },
    });

    render(
      <SgidAuthProvider auth={auth}>
        <RequireAuth>
          <p>conteúdo</p>
        </RequireAuth>
      </SgidAuthProvider>,
    );

    fireEvent.click(await screen.findByRole('button', { name: 'Tentar novamente' }));
    expect(auth.signIn).toHaveBeenCalledOnce();
  });

  it('telas trocadas no provedor valem para todas as guardas', async () => {
    render(
      <SgidAuthProvider auth={fakeAuth()} screens={{ unauthorized: <p>minha tela 403</p> }}>
        <RequireAuth roles="TESTE_ADMIN">
          <p>conteúdo</p>
        </RequireAuth>
      </SgidAuthProvider>,
    );

    expect(await screen.findByText('minha tela 403')).toBeTruthy();
  });
});

describe('volta para a página em que estava', () => {
  it('guarda a página antes de ir ao SGId e o callback devolve para ela', async () => {
    window.history.replaceState(null, '', '/admin/avisos?pagina=2#topo');
    const first = fakeAuth({ getUser: async () => null });

    const view = render(
      <SgidAuthProvider auth={first}>
        <RequireAuth>
          <p>conteúdo</p>
        </RequireAuth>
      </SgidAuthProvider>,
    );
    await waitFor(() => expect(first.signIn).toHaveBeenCalledOnce());
    view.unmount();

    window.history.replaceState(null, '', '/callback?code=x&state=y');
    const onSuccess = vi.fn();
    render(
      <SgidAuthProvider auth={fakeAuth()}>
        <SgidCallback onSuccess={onSuccess} />
      </SgidAuthProvider>,
    );

    await waitFor(() => expect(onSuccess).toHaveBeenCalledWith('/admin/avisos?pagina=2#topo'));
  });

  it('sem página guardada, ou com endereço de outro site, vai para a raiz', async () => {
    window.sessionStorage.setItem('sgid-auth:return-to', '//site-malicioso.com');
    const onSuccess = vi.fn();

    render(
      <SgidAuthProvider auth={fakeAuth()}>
        <SgidCallback onSuccess={onSuccess} />
      </SgidAuthProvider>,
    );

    await waitFor(() => expect(onSuccess).toHaveBeenCalledWith('/'));
  });

  it('falha no callback sem onError mostra a tela de erro padrão', async () => {
    render(
      <SgidAuthProvider auth={fakeAuth({ completeLogin: async () => Promise.reject(new Error('state')) })}>
        <SgidCallback />
      </SgidAuthProvider>,
    );

    expect(await screen.findByText('Não foi possível concluir o acesso')).toBeTruthy();
  });
});

describe('withSgid (axios)', () => {
  type Interceptor = (value: any) => any;

  function fakeAxios() {
    const handlers: { request?: Interceptor; ok?: Interceptor; fail?: Interceptor } = {};
    const instance = {
      defaults: {} as { withCredentials?: boolean },
      interceptors: {
        request: { use: (fn: Interceptor) => (handlers.request = fn) },
        response: { use: (ok: Interceptor, fail: Interceptor) => ((handlers.ok = ok), (handlers.fail = fail)) },
      },
      request: vi.fn(async (config: any) => ({ status: 200, config })),
    };
    return { instance, handlers };
  }

  const serverAuth = () => ({
    ...fakeAuth(),
    mode: 'server' as const,
    antiforgeryHeaders: vi.fn(async () => ({ 'X-XSRF-TOKEN': 'abc' })),
    resetAntiforgery: vi.fn(),
  });

  it('modo servidor: cookie e antiforgery só nas alterações', async () => {
    const { instance, handlers } = fakeAxios();
    withSgid(instance, serverAuth());

    expect(instance.defaults.withCredentials).toBe(true);
    expect((await handlers.request!({ method: 'get', headers: {} })).headers['X-XSRF-TOKEN']).toBeUndefined();
    expect((await handlers.request!({ method: 'post', headers: {} })).headers['X-XSRF-TOKEN']).toBe('abc');
  });

  it('token antiforgery recusado: renova e repete uma vez', async () => {
    const { instance, handlers } = fakeAxios();
    const auth = serverAuth();
    withSgid(instance, auth);

    const error = { config: { method: 'post' }, response: { status: 400, data: { tipo: 'Antiforgery' } } };
    await handlers.fail!(error);
    expect(auth.resetAntiforgery).toHaveBeenCalledOnce();
    expect(instance.request).toHaveBeenCalledOnce();

    await expect(handlers.fail!(error)).rejects.toBe(error);
    expect(instance.request).toHaveBeenCalledOnce();
  });

  it('modo legado: token no Authorization; 401 avisa a aplicação', async () => {
    const { instance, handlers } = fakeAxios();
    const onUnauthorized = vi.fn();
    withSgid(instance, { ...fakeAuth(), mode: 'legacy', getToken: () => 'tkn' } as SgidAuth, { onUnauthorized });

    expect(instance.defaults.withCredentials).toBeUndefined();
    expect((await handlers.request!({ method: 'get', headers: {} })).headers.Authorization).toBe('Bearer tkn');

    await act(async () => {
      await expect(handlers.fail!({ config: {}, response: { status: 401 } })).rejects.toBeTruthy();
    });
    expect(onUnauthorized).toHaveBeenCalledOnce();
  });
});

describe('SgidAuthMockProvider', () => {
  it('entrega a sessão pronta, sem passar por carregando', () => {
    function Nome() {
      const { user, hasRole } = useSgidAuth();
      return <p>{`${user?.name}|${hasRole('TESTE_GESTOR')}`}</p>;
    }

    render(
      <SgidAuthMockProvider user={ana}>
        <RequireAuth roles="TESTE_GESTOR">
          <Nome />
        </RequireAuth>
      </SgidAuthMockProvider>,
    );

    expect(screen.getByText('Ana|true')).toBeTruthy();
  });

  it('sem a role mostra na hora a tela de sem permissão', () => {
    render(
      <SgidAuthMockProvider user={ana}>
        <RequireAuth roles="TESTE_ADMIN">
          <p>conteúdo</p>
        </RequireAuth>
      </SgidAuthMockProvider>,
    );

    expect(screen.getByText('Acesso não permitido')).toBeTruthy();
  });
});
