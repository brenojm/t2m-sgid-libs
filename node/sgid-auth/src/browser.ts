/** Leitura e escrita de cookies legíveis por script (modo legado). */

export interface CookieScope {
  /** Domínio do cookie. Ausente prende ao host. */
  domain?: string;
}

export function readCookie(name: string): string | null {
  const prefix = `${encodeURIComponent(name)}=`;

  for (const part of document.cookie.split(';')) {
    const entry = part.trim();
    if (entry.startsWith(prefix)) {
      try {
        return decodeURIComponent(entry.slice(prefix.length)) || null;
      } catch {
        return null;
      }
    }
  }

  return null;
}

export function writeCookie(name: string, value: string, expires: Date, scope: CookieScope = {}): void {
  document.cookie = serialize(name, value, expires, scope.domain);
}

/**
 * Apaga o cookie nas duas variantes: a do domínio configurado e a presa ao host.
 *
 * As duas podem coexistir, porque o navegador aceita cookies de mesmo nome em escopos
 * diferentes e entrega só o primeiro ao leitor. Apagar uma só faria o logout parecer ter
 * funcionado.
 */
export function deleteCookie(name: string, scope: CookieScope = {}): void {
  const past = new Date(0);

  if (scope.domain) document.cookie = serialize(name, '', past, scope.domain);
  document.cookie = serialize(name, '', past, undefined);
}

function serialize(name: string, value: string, expires: Date, domain: string | undefined): string {
  const parts = [
    `${encodeURIComponent(name)}=${encodeURIComponent(value)}`,
    'path=/',
    `expires=${expires.toUTCString()}`,
    'SameSite=Lax',
  ];

  if (domain) parts.push(`domain=${domain}`);
  if (window.location.protocol === 'https:') parts.push('Secure');

  return parts.join('; ');
}

/**
 * Trava por aba que impede o laço de redirecionamento ao SGId.
 *
 * Se o usuário volta do SGId ainda sem sessão logo depois de ter ido, a segunda tentativa
 * mostra erro em vez de despachar o navegador de novo.
 *
 * A trava vence sozinha: um laço acontece em segundos, e quem volta à aplicação mais tarde
 * (por exemplo, depois de abandonar a tela de login) deve ser levado ao SGId normalmente,
 * e não cair numa tela de erro.
 */
export interface RedirectGuard {
  /** Houve uma ida ao SGId nesta aba, dentro da janela, sem que a sessão fosse estabelecida. */
  tried(): boolean;
  /** Registra uma ida ao SGId agora. */
  mark(): void;
  clear(): void;
}

/** Janela padrão da trava: 60 segundos. */
export const REDIRECT_GUARD_WINDOW_MS = 60_000;

export function createRedirectGuard(
  key = 'sgid-auth:login-redirect',
  windowMs: number = REDIRECT_GUARD_WINDOW_MS,
  now: () => number = Date.now,
): RedirectGuard {
  return {
    tried: () => {
      const markedAt = Number(safeStorage()?.getItem(key));
      const elapsed = now() - markedAt;
      return Number.isFinite(markedAt) && markedAt > 0 && elapsed >= 0 && elapsed < windowMs;
    },
    mark: () => safeStorage()?.setItem(key, String(now())),
    clear: () => safeStorage()?.removeItem(key),
  };
}

/** `sessionStorage` pode lançar em navegador com armazenamento bloqueado. */
export function safeStorage(): Storage | null {
  try {
    return window.sessionStorage;
  } catch {
    return null;
  }
}

/** Valor aleatório para o `state`, gerado com a fonte criptográfica do navegador. */
export function randomState(): string {
  const bytes = new Uint8Array(32);
  crypto.getRandomValues(bytes);
  return Array.from(bytes, (byte) => byte.toString(16).padStart(2, '0')).join('');
}
