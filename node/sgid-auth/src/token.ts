import type { SgidTokenUser, SgidUser } from './types.js';

/** Claims do token do SGId que interessam ao frontend. */
export interface SgidTokenClaims {
  exp?: number;
  Nome?: string;
  Email?: string;
  Matricula?: string;
  UsuarioId?: string;
  /** Uma entrada por sistema: `{clienteId}:ROLE_A,ROLE_B`. Vem como texto quando é uma só. */
  Sistemas?: string | string[];
  [claim: string]: unknown;
}

/**
 * Lê o conteúdo do token sem conferir a assinatura.
 *
 * Serve só para a interface: navegação e exibição. Quem decide o acesso é a API, que
 * confere a assinatura em toda requisição.
 */
export function decodeToken(token: string): SgidTokenClaims | null {
  const payload = token.split('.')[1];
  if (!payload) return null;

  try {
    const base64 = payload.replace(/-/g, '+').replace(/_/g, '/');
    const padded = base64.padEnd(base64.length + ((4 - (base64.length % 4)) % 4), '=');
    const bytes = Uint8Array.from(atob(padded), (char) => char.charCodeAt(0));
    const claims: unknown = JSON.parse(new TextDecoder().decode(bytes));

    return claims && typeof claims === 'object' ? (claims as SgidTokenClaims) : null;
  } catch {
    return null;
  }
}

/** Indica se o token ainda não venceu. Token sem `exp` é tratado como vencido. */
export function isTokenAlive(claims: SgidTokenClaims | null, now: number = Date.now()): boolean {
  return typeof claims?.exp === 'number' && claims.exp * 1000 > now;
}

/**
 * Roles que pertencem a `clientId` na claim `Sistemas`. Entradas de outros sistemas e
 * entradas malformadas são ignoradas.
 */
export function extractRoles(sistemas: SgidTokenClaims['Sistemas'], clientId: string): string[] {
  const wanted = clientId.trim().toLowerCase();
  if (!wanted || sistemas === undefined || sistemas === null) return [];

  const entries = Array.isArray(sistemas) ? sistemas : [sistemas];
  const roles: string[] = [];

  for (const entry of entries) {
    if (typeof entry !== 'string') continue;

    const separator = entry.indexOf(':');
    if (separator < 0) continue;
    if (entry.slice(0, separator).trim().toLowerCase() !== wanted) continue;

    for (const role of entry.slice(separator + 1).split(',')) {
      const name = role.trim();
      if (name && !roles.includes(name)) roles.push(name);
    }
  }

  return roles;
}

/** Monta o usuário a partir das claims, com as roles do sistema `clientId`. */
export function userFromClaims(claims: SgidTokenClaims, clientId: string): SgidTokenUser {
  return {
    name: typeof claims.Nome === 'string' ? claims.Nome : '',
    email: typeof claims.Email === 'string' ? claims.Email : '',
    roles: extractRoles(claims.Sistemas, clientId),
    matricula: typeof claims.Matricula === 'string' && claims.Matricula ? claims.Matricula : null,
  };
}

/** Indica se o usuário possui pelo menos uma das roles. */
export function hasAnyRole(user: Pick<SgidUser, 'roles'> | null | undefined, ...roles: string[]): boolean {
  return roles.some((role) => user?.roles.includes(role) ?? false);
}
