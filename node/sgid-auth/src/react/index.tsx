import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState,
  type CSSProperties,
  type ReactNode,
} from 'react';
import { createRedirectGuard, safeStorage } from '../browser.js';
import { hasAnyRole } from '../token.js';
import type { SgidAuth, SgidAuthStatus, SgidUser } from '../types.js';

/** O que {@link useSgidAuth} entrega aos componentes. */
export interface SgidAuthContextValue<TUser extends SgidUser = SgidUser> {
  status: SgidAuthStatus;
  user: TUser | null;
  /** Envia o navegador ao SGId. */
  signIn: () => void;
  /** Encerra a sessão neste sistema. Não navegue depois: a guarda cuida disso. */
  signOut: () => Promise<void>;
  /** Consulta de novo quem é o usuário. */
  refresh: () => Promise<void>;
  /** Indica se o usuário possui pelo menos uma das roles. */
  hasRole: (...roles: string[]) => boolean;
  /** O cliente criado por `createSgidAuth`, para chamar a API. */
  auth: SgidAuth<TUser>;
}

/**
 * Telas mostradas pela guarda e pelo callback. Cada sistema pode trocar qualquer uma pela
 * sua; as que não forem trocadas usam a tela padrão, simples e sem dependência de UI.
 */
export interface SgidScreens {
  /** Enquanto a sessão é verificada ou o navegador vai ao SGId. */
  loading?: ReactNode;
  /** Usuário autenticado sem a role exigida. */
  unauthorized?: ReactNode;
  /**
   * O login não pôde ser concluído. Recebe `retry`, que libera a trava e volta ao SGId.
   */
  error?: (retry: () => void) => ReactNode;
}

const SgidAuthContext = createContext<SgidAuthContextValue | null>(null);
const ScreensContext = createContext<Required<SgidScreens> | null>(null);

const guard = createRedirectGuard();
const RETURN_TO_KEY = 'sgid-auth:return-to';

export interface SgidAuthProviderProps {
  /** Cliente criado uma vez, fora do componente, por `createSgidAuth`. */
  auth: SgidAuth;
  /** Troca as telas padrão de carregamento, erro e sem permissão. */
  screens?: SgidScreens;
  children: ReactNode;
}

/**
 * Resolve a identidade do usuário e a disponibiliza para a árvore.
 *
 * O provedor não redireciona sozinho: quem decide enviar o usuário ao SGId é
 * {@link RequireAuth}, que tem a trava contra laço de redirecionamento.
 */
export function SgidAuthProvider({ auth, screens, children }: SgidAuthProviderProps) {
  const [status, setStatus] = useState<SgidAuthStatus>('loading');
  const [user, setUser] = useState<SgidUser | null>(null);
  const latest = useRef(0);

  const refresh = useCallback(async () => {
    // Só a consulta mais recente vale. Na rota /callback a consulta inicial (ainda sem
    // sessão) pode responder depois da que roda ao fim do login e desfazer a sessão.
    const id = ++latest.current;

    try {
      const current = await auth.getUser();
      if (id !== latest.current) return;
      setUser(current);
      setStatus(current ? 'authenticated' : 'unauthenticated');
    } catch {
      if (id !== latest.current) return;
      setUser(null);
      setStatus('failed');
    }
  }, [auth]);

  useEffect(() => {
    void refresh();
  }, [refresh]);

  const signIn = useCallback(() => auth.signIn(), [auth]);

  const signOut = useCallback(async () => {
    await auth.signOut();
    latest.current++;
    guard.clear();
    setUser(null);
    setStatus('unauthenticated');
  }, [auth]);

  const hasRole = useCallback((...roles: string[]) => hasAnyRole(user, ...roles), [user]);

  const value = useMemo<SgidAuthContextValue>(
    () => ({ status, user, signIn, signOut, refresh, hasRole, auth }),
    [status, user, signIn, signOut, refresh, hasRole, auth],
  );

  return (
    <SgidAuthContext.Provider value={value}>
      <ScreensProvider screens={screens}>{children}</ScreensProvider>
    </SgidAuthContext.Provider>
  );
}

function ScreensProvider({ screens, children }: { screens?: SgidScreens; children: ReactNode }) {
  const resolvedScreens = useMemo<Required<SgidScreens>>(
    () => ({
      loading: screens?.loading ?? <DefaultScreen message="Carregando…" />,
      unauthorized: screens?.unauthorized ?? (
        <DefaultScreen title="Acesso não permitido" message="Você não tem permissão para acessar esta página." />
      ),
      error:
        screens?.error ??
        ((retry) => (
          <DefaultScreen
            title="Não foi possível concluir o acesso"
            message="O serviço de login pode estar indisponível. Tente novamente; se persistir, procure o suporte."
            action={{ label: 'Tentar novamente', onClick: retry }}
          />
        )),
    }),
    [screens?.loading, screens?.unauthorized, screens?.error],
  );

  return <ScreensContext.Provider value={resolvedScreens}>{children}</ScreensContext.Provider>;
}

/** Sessão atual. Só funciona dentro de {@link SgidAuthProvider}. */
export function useSgidAuth<TUser extends SgidUser = SgidUser>(): SgidAuthContextValue<TUser> {
  const context = useContext(SgidAuthContext);
  if (!context) throw new Error('useSgidAuth deve ser usado dentro de SgidAuthProvider.');
  return context as unknown as SgidAuthContextValue<TUser>;
}

function useScreens(): Required<SgidScreens> {
  const screens = useContext(ScreensContext);
  if (!screens) throw new Error('RequireAuth e SgidCallback devem ser usados dentro de SgidAuthProvider.');
  return screens;
}

/** Libera a trava e volta ao SGId: a nova tentativa partiu do usuário. */
function useRetry(): () => void {
  const { signIn } = useSgidAuth();
  return useCallback(() => {
    guard.clear();
    signIn();
  }, [signIn]);
}

export interface RequireAuthProps {
  /** Role exigida, ou várias: possuir qualquer uma delas basta. Sem isto, basta estar autenticado. */
  roles?: string | string[];
  children: ReactNode;
  /** Troca a tela de carregamento só aqui. */
  fallback?: ReactNode;
  /** Troca a tela de sem permissão só aqui. */
  unauthorized?: ReactNode;
  /** Troca a tela de erro só aqui. */
  error?: ReactNode;
  /** Envia ao SGId sozinho quando não há sessão. Padrão `true`. */
  autoSignIn?: boolean;
}

/**
 * Protege um trecho da interface.
 *
 * É proteção de navegação, não de segurança: a API revalida toda requisição.
 *
 * Sem sessão, o usuário é enviado ao SGId e, ao voltar, cai na página em que estava. Uma
 * trava por aba evita o laço: se ele volta ainda sem sessão, a segunda vez mostra o erro
 * em vez de despachar de novo.
 */
export function RequireAuth({
  roles,
  children,
  fallback,
  unauthorized,
  error,
  autoSignIn = true,
}: RequireAuthProps) {
  const { status, user, signIn } = useSgidAuth();
  const screens = useScreens();
  const retry = useRetry();

  const alreadyTried = guard.tried();
  const shouldRedirect = autoSignIn && status === 'unauthenticated' && !alreadyTried;

  useEffect(() => {
    if (status === 'authenticated') {
      guard.clear();
      return;
    }

    if (shouldRedirect) {
      guard.mark();
      safeStorage()?.setItem(RETURN_TO_KEY, currentPath());
      signIn();
    }
  }, [status, shouldRedirect, signIn]);

  const errorScreen = error ?? screens.error(retry);

  if (status === 'failed') return <>{errorScreen}</>;
  if (status === 'loading' || shouldRedirect) return <>{fallback ?? screens.loading}</>;
  if (status === 'unauthenticated') return <>{errorScreen}</>;

  const accepted = roles === undefined ? [] : Array.isArray(roles) ? roles : [roles];

  if (accepted.length > 0 && !hasAnyRole(user, ...accepted)) return <>{unauthorized ?? screens.unauthorized}</>;

  return <>{children}</>;
}

export interface SgidCallbackProps {
  /**
   * Chamado com a sessão estabelecida e a página em que o usuário estava. Padrão: abre
   * essa página. Passe o `navigate` do roteador para evitar recarregar.
   */
  onSuccess?: (returnTo: string) => void;
  /** Chamado quando o login não pôde ser concluído. Padrão: mostra a tela de erro. */
  onError?: (error: unknown) => void;
  /** Troca a tela mostrada enquanto o login é concluído. */
  children?: ReactNode;
}

/**
 * Conteúdo da rota `/callback`, para onde o SGId devolve o navegador.
 *
 * A rota precisa ser pública: neste momento ainda não existe sessão.
 */
export function SgidCallback({ onSuccess, onError, children }: SgidCallbackProps) {
  const { auth, refresh } = useSgidAuth();
  const screens = useScreens();
  const retry = useRetry();
  const started = useRef(false);
  const handlers = useRef({ onSuccess, onError });
  handlers.current = { onSuccess, onError };
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    // O código é de uso único: o modo estrito do React monta o efeito duas vezes em
    // desenvolvimento, e a segunda troca falharia.
    if (started.current) return;
    started.current = true;

    auth
      .completeLogin()
      .then(async () => {
        guard.clear();
        await refresh();
        const returnTo = takeReturnTo();
        if (handlers.current.onSuccess) handlers.current.onSuccess(returnTo);
        else window.location.replace(returnTo);
      })
      .catch((error: unknown) => {
        // A volta ao SGId acabou de falhar: renova a trava para que a guarda mostre o erro
        // em vez de despachar de novo, mesmo que a ida tenha sido há mais de um minuto.
        guard.mark();
        if (handlers.current.onError) handlers.current.onError(error);
        else setFailed(true);
      });
  }, [auth, refresh]);

  if (failed) return <>{screens.error(retry)}</>;

  return <>{children ?? screens.loading}</>;
}

function currentPath(): string {
  const { pathname, search, hash } = window.location;
  return `${pathname}${search}${hash}`;
}

/** Página guardada antes da ida ao SGId. Só caminhos do próprio site: nada de `//outro`. */
function takeReturnTo(): string {
  const storage = safeStorage();
  const saved = storage?.getItem(RETURN_TO_KEY);
  storage?.removeItem(RETURN_TO_KEY);

  if (!saved || !saved.startsWith('/') || saved.startsWith('//') || saved.startsWith('/\\')) return '/';
  if (saved.startsWith('/callback')) return '/';
  return saved;
}

const screenStyle: CSSProperties = {
  minHeight: '100vh',
  display: 'flex',
  flexDirection: 'column',
  alignItems: 'center',
  justifyContent: 'center',
  gap: 12,
  padding: 24,
  textAlign: 'center',
  fontFamily: 'inherit',
};

const buttonStyle: CSSProperties = {
  marginTop: 8,
  padding: '8px 20px',
  border: 'none',
  borderRadius: 6,
  background: '#1f4e8c',
  color: '#fff',
  font: 'inherit',
  cursor: 'pointer',
};

function DefaultScreen({
  title,
  message,
  action,
}: {
  title?: string;
  message: string;
  action?: { label: string; onClick: () => void };
}) {
  return (
    <div role={title ? 'alert' : 'status'} style={screenStyle}>
      {title && <h1 style={{ margin: 0, fontSize: '1.4rem' }}>{title}</h1>}
      <p style={{ margin: 0, maxWidth: 460, opacity: 0.8 }}>{message}</p>
      {action && (
        <button type="button" style={buttonStyle} onClick={action.onClick}>
          {action.label}
        </button>
      )}
    </div>
  );
}

export interface SgidAuthMockProviderProps {
  /** Usuário da sessão. Ausente ou `null`: sem sessão. */
  user?: SgidUser | null;
  /** Padrão: `authenticated` com usuário, `unauthenticated` sem. */
  status?: SgidAuthStatus;
  /** Substitui operações do cliente, por exemplo `signOut: vi.fn()`. */
  auth?: Partial<SgidAuth>;
  screens?: SgidScreens;
  children: ReactNode;
}

/**
 * Provedor para testes da aplicação: entrega a sessão pronta, sem chamar a API.
 *
 * @example
 * render(<SgidAuthMockProvider user={{ name: 'Ana', email: 'ana@t2mlab.com', roles: ['X_ADMIN'] }}><Tela /></SgidAuthMockProvider>);
 */
export function SgidAuthMockProvider({ user = null, status, auth, screens, children }: SgidAuthMockProviderProps) {
  const client = useMemo<SgidAuth>(
    () => ({
      mode: 'server',
      getUser: async () => user,
      signIn: () => {},
      completeLogin: async () => {},
      signOut: async () => {},
      request: (async () => undefined) as SgidAuth['request'],
      ...auth,
    }),
    [auth, user],
  );

  const value = useMemo<SgidAuthContextValue>(
    () => ({
      status: status ?? (user ? 'authenticated' : 'unauthenticated'),
      user,
      signIn: () => client.signIn(),
      signOut: () => client.signOut(),
      refresh: async () => {},
      hasRole: (...roles: string[]) => hasAnyRole(user, ...roles),
      auth: client,
    }),
    [status, user, client],
  );

  return (
    <SgidAuthContext.Provider value={value}>
      <ScreensProvider screens={screens}>{children}</ScreensProvider>
    </SgidAuthContext.Provider>
  );
}
