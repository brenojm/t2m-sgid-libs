import { createLegacyAuth } from './legacy.js';
import { createServerAuth } from './server.js';
import type {
  LegacySgidAuth,
  LegacySgidAuthConfig,
  ServerSgidAuth,
  ServerSgidAuthConfig,
  SgidAuthConfig,
  SgidUser,
} from './types.js';

/**
 * Cria o cliente de autenticação do SGId.
 *
 * - `mode: 'server'`: a API do sistema conclui o login (`T2M.SGId.Login`). É o padrão
 *   recomendado.
 * - `mode: 'legacy'`: o navegador troca o código e guarda o token. Só para migração.
 */
export function createSgidAuth<TUser extends SgidUser = SgidUser>(
  config: ServerSgidAuthConfig,
): ServerSgidAuth<TUser>;
export function createSgidAuth<TUser extends SgidUser = SgidUser>(
  config: LegacySgidAuthConfig,
): LegacySgidAuth<TUser>;
export function createSgidAuth<TUser extends SgidUser = SgidUser>(
  config: SgidAuthConfig,
): ServerSgidAuth<TUser> | LegacySgidAuth<TUser> {
  switch (config.mode ?? 'server') {
    case 'server':
      return createServerAuth<TUser>(config as ServerSgidAuthConfig);
    case 'legacy':
      return createLegacyAuth<TUser>(config as LegacySgidAuthConfig);
    default:
      throw new Error("@t2m/sgid-auth: 'mode' deve ser 'server' ou 'legacy'.");
  }
}

export { withSgid } from './axios.js';
export type { AxiosLikeInstance, WithSgidOptions } from './axios.js';
export { SgidApiError, SgidLoginError } from './http.js';
export type { SgidApiErrorBody } from './http.js';
export { decodeToken, extractRoles, hasAnyRole, isTokenAlive } from './token.js';
export type { SgidTokenClaims } from './token.js';
export { REDIRECT_GUARD_WINDOW_MS, createRedirectGuard } from './browser.js';
export type { RedirectGuard } from './browser.js';
export type {
  LegacySgidAuth,
  LegacySgidAuthConfig,
  ServerSgidAuth,
  ServerSgidAuthConfig,
  SgidAuth,
  SgidAuthConfig,
  SgidAuthStatus,
  SgidRequestInit,
  SgidTokenUser,
  SgidUser,
} from './types.js';
