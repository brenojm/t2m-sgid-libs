import { StrictMode } from 'react';
import { act, cleanup, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { SgidAuth, SgidUser } from '../src/index.js';
import { RequireAuth, SgidAuthProvider, SgidCallback, useSgidAuth } from '../src/react/index.js';
import { clearBrowserState } from './helpers.js';

const ana: SgidUser = { name: 'Ana', email: 'ana@t2mlab.com', roles: ['TESTE_GESTOR'] };

function fakeAuth(overrides: Partial<SgidAuth> = {}): SgidAuth & { [K in keyof SgidAuth]: SgidAuth[K] } {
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

const slots = {
  fallback: <p>carregando</p>,
  unauthorized: <p>sem permissão</p>,
  error: <p>erro de login</p>,
};

beforeEach(clearBrowserState);
afterEach(cleanup);

describe('SgidAuthProvider', () => {
  function Status() {
    const { status, user, hasRole } = useSgidAuth();
    return <p>{`${status}|${user?.name ?? '-'}|${hasRole('TESTE_GESTOR')}`}</p>;
  }

  it('começa carregando e passa a autenticado', async () => {
    render(
      <SgidAuthProvider auth={fakeAuth()}>
        <Status />
      </SgidAuthProvider>,
    );

    expect(screen.getByText('loading|-|false')).toBeTruthy();
    expect(await screen.findByText('authenticated|Ana|true')).toBeTruthy();
  });

  it('sem sessão fica não autenticado', async () => {
    render(
      <SgidAuthProvider auth={fakeAuth({ getUser: async () => null })}>
        <Status />
      </SgidAuthProvider>,
    );

    expect(await screen.findByText('unauthenticated|-|false')).toBeTruthy();
  });

  it('falha na verificação vira failed, e não um pedido de login', async () => {
    const auth = fakeAuth({
      getUser: async () => {
        throw new Error('API fora do ar');
      },
    });

    render(
      <SgidAuthProvider auth={auth}>
        <Status />
      </SgidAuthProvider>,
    );

    expect(await screen.findByText('failed|-|false')).toBeTruthy();
    expect(auth.signIn).not.toHaveBeenCalled();
  });

  it('signOut encerra a sessão na tela', async () => {
    const auth = fakeAuth();
    let signOut: () => Promise<void> = async () => undefined;

    function Capture() {
      signOut = useSgidAuth().signOut;
      return <Status />;
    }

    render(
      <SgidAuthProvider auth={auth}>
        <Capture />
      </SgidAuthProvider>,
    );
    await screen.findByText('authenticated|Ana|true');

    await act(() => signOut());

    expect(auth.signOut).toHaveBeenCalledOnce();
    expect(screen.getByText('unauthenticated|-|false')).toBeTruthy();
  });

  it('resposta antiga de /me não desfaz a sessão da mais recente', async () => {
    let releaseFirst: (value: SgidUser | null) => void = () => undefined;
    let calls = 0;
    const auth = fakeAuth({
      getUser: () => {
        calls++;
        return calls === 1 ? new Promise<SgidUser | null>((resolve) => (releaseFirst = resolve)) : Promise.resolve(ana);
      },
    });
    let refresh: () => Promise<void> = async () => undefined;

    function Capture() {
      refresh = useSgidAuth().refresh;
      return <Status />;
    }

    render(
      <SgidAuthProvider auth={auth}>
        <Capture />
      </SgidAuthProvider>,
    );

    await act(() => refresh());
    expect(screen.getByText('authenticated|Ana|true')).toBeTruthy();

    await act(async () => releaseFirst(null));
    expect(screen.getByText('authenticated|Ana|true')).toBeTruthy();
  });

  it('useSgidAuth fora do provedor explica o erro', () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined);

    expect(() => render(<Status />)).toThrow('dentro de SgidAuthProvider');
  });
});

describe('RequireAuth', () => {
  const renderGuarded = (auth: SgidAuth, roles?: string | string[]) =>
    render(
      <SgidAuthProvider auth={auth}>
        <RequireAuth roles={roles} {...slots}>
          <p>conteúdo protegido</p>
        </RequireAuth>
      </SgidAuthProvider>,
    );

  it('mostra o conteúdo a quem está autenticado', async () => {
    renderGuarded(fakeAuth());

    expect(screen.getByText('carregando')).toBeTruthy();
    expect(await screen.findByText('conteúdo protegido')).toBeTruthy();
  });

  it('aceita qualquer uma das roles pedidas', async () => {
    renderGuarded(fakeAuth(), ['TESTE_ADMIN', 'TESTE_GESTOR']);

    expect(await screen.findByText('conteúdo protegido')).toBeTruthy();
  });

  it('sem a role mostra o aviso de permissão e não redireciona', async () => {
    const auth = fakeAuth();
    renderGuarded(auth, 'TESTE_ADMIN');

    expect(await screen.findByText('sem permissão')).toBeTruthy();
    expect(screen.queryByText('conteúdo protegido')).toBeNull();
    expect(auth.signIn).not.toHaveBeenCalled();
  });

  it('sem sessão envia ao SGId uma vez e mantém o aviso de carregamento', async () => {
    const auth = fakeAuth({ getUser: async () => null });
    renderGuarded(auth);

    await waitFor(() => expect(auth.signIn).toHaveBeenCalledOnce());
    expect(screen.queryByText('conteúdo protegido')).toBeNull();
    expect(screen.queryByText('erro de login')).toBeNull();
  });

  it('voltou do SGId ainda sem sessão: mostra erro em vez de redirecionar de novo', async () => {
    const first = fakeAuth({ getUser: async () => null });
    renderGuarded(first);
    await waitFor(() => expect(first.signIn).toHaveBeenCalledOnce());
    cleanup();

    const second = fakeAuth({ getUser: async () => null });
    renderGuarded(second);

    expect(await screen.findByText('erro de login')).toBeTruthy();
    expect(second.signIn).not.toHaveBeenCalled();
  });

  it('quem abandona o SGId e volta depois da janela é redirecionado de novo', async () => {
    const first = fakeAuth({ getUser: async () => null });
    renderGuarded(first);
    await waitFor(() => expect(first.signIn).toHaveBeenCalledOnce());
    cleanup();

    // Simula a ida ao SGId há mais de um minuto.
    sessionStorage.setItem('sgid-auth:login-redirect', String(Date.now() - 61_000));

    const later = fakeAuth({ getUser: async () => null });
    renderGuarded(later);

    await waitFor(() => expect(later.signIn).toHaveBeenCalledOnce());
    expect(screen.queryByText('erro de login')).toBeNull();
  });

  it('falha no callback mostra o erro mesmo que a ida ao SGId tenha sido há tempo', async () => {
    sessionStorage.setItem('sgid-auth:login-redirect', String(Date.now() - 120_000));

    render(
      <SgidAuthProvider auth={fakeAuth({ getUser: async () => null, completeLogin: async () => { throw new Error('x'); } })}>
        <SgidCallback onSuccess={() => undefined} />
      </SgidAuthProvider>,
    );
    await waitFor(() => expect(Number(sessionStorage.getItem('sgid-auth:login-redirect'))).toBeGreaterThan(Date.now() - 5_000));
    cleanup();

    const next = fakeAuth({ getUser: async () => null });
    renderGuarded(next);

    expect(await screen.findByText('erro de login')).toBeTruthy();
    expect(next.signIn).not.toHaveBeenCalled();
  });

  it('login bem-sucedido libera a trava para uma próxima expiração', async () => {
    const first = fakeAuth({ getUser: async () => null });
    renderGuarded(first);
    await waitFor(() => expect(first.signIn).toHaveBeenCalledOnce());
    cleanup();

    renderGuarded(fakeAuth());
    await screen.findByText('conteúdo protegido');
    cleanup();

    const third = fakeAuth({ getUser: async () => null });
    renderGuarded(third);

    await waitFor(() => expect(third.signIn).toHaveBeenCalledOnce());
  });

  it('falha na verificação mostra erro sem redirecionar', async () => {
    const auth = fakeAuth({
      getUser: async () => {
        throw new Error('API fora do ar');
      },
    });
    renderGuarded(auth);

    expect(await screen.findByText('erro de login')).toBeTruthy();
    expect(auth.signIn).not.toHaveBeenCalled();
  });

  it('autoSignIn desligado não redireciona', async () => {
    const auth = fakeAuth({ getUser: async () => null });

    render(
      <SgidAuthProvider auth={auth}>
        <RequireAuth autoSignIn={false} {...slots}>
          <p>conteúdo protegido</p>
        </RequireAuth>
      </SgidAuthProvider>,
    );

    expect(await screen.findByText('erro de login')).toBeTruthy();
    expect(auth.signIn).not.toHaveBeenCalled();
  });
});

describe('SgidCallback', () => {
  it('conclui o login, recarrega o usuário e avisa o sucesso', async () => {
    let logged = false;
    const auth = fakeAuth({
      getUser: vi.fn(async () => (logged ? ana : null)),
      completeLogin: vi.fn(async () => {
        logged = true;
      }),
    });
    const onSuccess = vi.fn();
    const onError = vi.fn();

    render(
      <SgidAuthProvider auth={auth}>
        <SgidCallback onSuccess={onSuccess} onError={onError}>
          <p>finalizando</p>
        </SgidCallback>
      </SgidAuthProvider>,
    );

    expect(screen.getByText('finalizando')).toBeTruthy();
    await waitFor(() => expect(onSuccess).toHaveBeenCalledOnce());
    expect(auth.completeLogin).toHaveBeenCalledOnce();
    expect(onError).not.toHaveBeenCalled();
  });

  it('troca o código uma vez só no modo estrito do React', async () => {
    const auth = fakeAuth();
    const onSuccess = vi.fn();

    render(
      <StrictMode>
        <SgidAuthProvider auth={auth}>
          <SgidCallback onSuccess={onSuccess} />
        </SgidAuthProvider>
      </StrictMode>,
    );

    await waitFor(() => expect(onSuccess).toHaveBeenCalled());
    expect(auth.completeLogin).toHaveBeenCalledOnce();
  });

  it('avisa a falha e não o sucesso', async () => {
    const failure = new Error('Sessão de login inválida ou expirada.');
    const auth = fakeAuth({
      getUser: async () => null,
      completeLogin: async () => {
        throw failure;
      },
    });
    const onSuccess = vi.fn();
    const onError = vi.fn();

    render(
      <SgidAuthProvider auth={auth}>
        <SgidCallback onSuccess={onSuccess} onError={onError} />
      </SgidAuthProvider>,
    );

    await waitFor(() => expect(onError).toHaveBeenCalledWith(failure));
    expect(onSuccess).not.toHaveBeenCalled();
  });

  it('login concluído pelo callback libera a trava de redirecionamento', async () => {
    const stuck = fakeAuth({ getUser: async () => null });
    render(
      <SgidAuthProvider auth={stuck}>
        <RequireAuth {...slots}>
          <p>conteúdo protegido</p>
        </RequireAuth>
      </SgidAuthProvider>,
    );
    await waitFor(() => expect(stuck.signIn).toHaveBeenCalledOnce());
    cleanup();

    const onSuccess = vi.fn();
    render(
      <SgidAuthProvider auth={fakeAuth()}>
        <SgidCallback onSuccess={onSuccess} />
      </SgidAuthProvider>,
    );
    await waitFor(() => expect(onSuccess).toHaveBeenCalledOnce());
    cleanup();

    const expired = fakeAuth({ getUser: async () => null });
    render(
      <SgidAuthProvider auth={expired}>
        <RequireAuth {...slots}>
          <p>conteúdo protegido</p>
        </RequireAuth>
      </SgidAuthProvider>,
    );

    await waitFor(() => expect(expired.signIn).toHaveBeenCalledOnce());
  });
});
