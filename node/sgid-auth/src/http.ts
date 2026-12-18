import type { SgidRequestInit } from './types.js';

/** Corpo de erro no contrato adotado pelas APIs da T2M. */
export interface SgidApiErrorBody {
  titulo?: string;
  status?: number;
  tipo?: string;
  detalhes?: string;
  instancia?: string;
}

/** A API respondeu com um status de erro. */
export class SgidApiError extends Error {
  readonly status: number;
  readonly body: SgidApiErrorBody | null;

  constructor(status: number, body: SgidApiErrorBody | null) {
    super(body?.detalhes ?? `A requisição falhou com status ${status}.`);
    this.name = 'SgidApiError';
    this.status = status;
    this.body = body;
  }
}

/** O login não pôde ser iniciado ou concluído. */
export class SgidLoginError extends Error {
  constructor(message: string, options?: { cause?: unknown }) {
    super(message);
    this.name = 'SgidLoginError';
    if (options?.cause !== undefined) {
      (this as { cause?: unknown }).cause = options.cause;
    }
  }
}

export function requireConfig(value: string | undefined, name: string): string {
  const trimmed = value?.trim();
  if (!trimmed) {
    throw new Error(`@t2m/sgid-auth: '${name}' não foi informado.`);
  }
  return trimmed;
}

export const trimTrailingSlash = (value: string): string => value.replace(/\/+$/, '');

export function resolveUrl(baseUrl: string, path: string): string {
  if (/^https?:\/\//i.test(path)) return path;
  return `${baseUrl}${path.startsWith('/') ? '' : '/'}${path}`;
}

export const isMutation = (method: string | undefined): boolean =>
  !['GET', 'HEAD', 'OPTIONS'].includes((method ?? 'GET').toUpperCase());

const isPassthroughBody = (body: unknown): body is BodyInit =>
  typeof body === 'string' ||
  (typeof FormData !== 'undefined' && body instanceof FormData) ||
  (typeof Blob !== 'undefined' && body instanceof Blob) ||
  (typeof URLSearchParams !== 'undefined' && body instanceof URLSearchParams) ||
  body instanceof ArrayBuffer;

/**
 * Faz a chamada e interpreta a resposta: 204 vira `undefined`, erro vira
 * {@link SgidApiError} com o corpo no contrato da T2M quando houver.
 */
export async function send<T>(
  fetchFn: typeof fetch,
  url: string,
  init: SgidRequestInit,
  extra: { headers?: Record<string, string>; credentials?: RequestCredentials },
): Promise<T> {
  const headers: Record<string, string> = { Accept: 'application/json' };
  let body: BodyInit | undefined;

  if (init.body !== undefined && init.body !== null) {
    if (isPassthroughBody(init.body)) {
      body = init.body;
    } else {
      body = JSON.stringify(init.body);
      headers['Content-Type'] = 'application/json';
    }
  }

  const response = await fetchFn(url, {
    method: init.method ?? 'GET',
    body,
    signal: init.signal,
    credentials: extra.credentials,
    headers: { ...headers, ...extra.headers, ...init.headers },
  });

  if (!response.ok) {
    let errorBody: SgidApiErrorBody | null = null;
    try {
      errorBody = (await response.json()) as SgidApiErrorBody;
    } catch {
      // Resposta sem corpo JSON: o status já basta.
    }
    throw new SgidApiError(response.status, errorBody);
  }

  if (response.status === 204) return undefined as T;

  const text = await response.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

export const defaultFetch = (): typeof fetch => (input, init) => globalThis.fetch(input, init);

export const defaultRedirect = (url: string): void => {
  window.location.assign(url);
};
