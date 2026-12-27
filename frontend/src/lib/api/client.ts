import { ApiError, normalizeApiError } from "@/lib/api/errors";

const API_ROOT = "/api/v1";
export const SESSION_EXPIRED_EVENT = "cmp:session-expired";
let csrfRequestToken: string | null = null;
let csrfRequest: Promise<string> | null = null;
const CSRF_REJECTION_MESSAGE = "A valid CSRF token is required.";

type CsrfResponse = { requestToken: string; headerName: string };

async function getCsrfRequestToken(): Promise<string> {
  if (csrfRequestToken) return csrfRequestToken;
  if (!csrfRequest) {
    csrfRequest = (async () => {
      const response = await fetch(`${API_ROOT}/auth/csrf`, {
        method: "GET",
        credentials: "same-origin",
        cache: "no-store",
        headers: { Accept: "application/json" },
      });

      if (!response.ok) throw await normalizeApiError(response);
      const result = (await response.json()) as CsrfResponse;
      if (!result.requestToken || result.headerName !== "X-CSRF-TOKEN") {
        throw new ApiError("The server returned an invalid antiforgery response.", response.status);
      }
      csrfRequestToken = result.requestToken;
      return result.requestToken;
    })().finally(() => {
      csrfRequest = null;
    });
  }
  return csrfRequest;
}

export function clearCsrfRequestToken(): void {
  csrfRequestToken = null;
  csrfRequest = null;
}

function discardCsrfRequestToken(token: string): void {
  if (csrfRequestToken === token) clearCsrfRequestToken();
}

type ApiRequestOptions = Omit<RequestInit, "body" | "credentials"> & {
  body?: unknown;
};

export async function apiRequest<T>(path: `/auth/${string}` | `/companies${string}` | `/companies/${string}/projects${string}`, options: ApiRequestOptions = {}): Promise<T> {
  const method = (options.method ?? "GET").toUpperCase();
  const headers = new Headers(options.headers);
  headers.set("Accept", "application/json");

  if (options.body !== undefined) headers.set("Content-Type", "application/json");
  const unsafe = !["GET", "HEAD", "OPTIONS"].includes(method);
  const requestBody = options.body === undefined ? undefined : JSON.stringify(options.body);
  const send = (csrfToken?: string) => {
    const requestHeaders = new Headers(headers);
    if (csrfToken) requestHeaders.set("X-CSRF-TOKEN", csrfToken);
    return fetch(`${API_ROOT}${path}`, {
      ...options,
      method,
      headers: requestHeaders,
      credentials: "same-origin",
      body: requestBody,
    });
  };

  let csrfToken: string | undefined;
  if (unsafe) csrfToken = await getCsrfRequestToken();
  let response = await send(csrfToken);

  if (unsafe && csrfToken && response.status === 400) {
    const failure = await normalizeApiError(response.clone());
    if (failure.message === CSRF_REJECTION_MESSAGE) {
      discardCsrfRequestToken(csrfToken);
      csrfToken = await getCsrfRequestToken();
      response = await send(csrfToken);
    }
  }

  if (!response.ok) {
    if (response.status === 401 && !["/auth/login", "/auth/me", "/auth/register", "/auth/confirm-email"].includes(path)) {
      window.dispatchEvent(new Event(SESSION_EXPIRED_EVENT));
    }
    throw await normalizeApiError(response);
  }
  if (response.status === 204) return undefined as T;
  return (await response.json()) as T;
}
