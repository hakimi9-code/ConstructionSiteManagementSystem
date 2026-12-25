import { ApiError, normalizeApiError } from "@/lib/api/errors";

const API_ROOT = "/api/v1";
let csrfRequestToken: string | null = null;
let csrfRequest: Promise<string> | null = null;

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

type ApiRequestOptions = Omit<RequestInit, "body" | "credentials"> & {
  body?: unknown;
};

export async function apiRequest<T>(path: `/auth/${string}` | `/companies${string}`, options: ApiRequestOptions = {}): Promise<T> {
  const method = (options.method ?? "GET").toUpperCase();
  const headers = new Headers(options.headers);
  headers.set("Accept", "application/json");

  if (options.body !== undefined) headers.set("Content-Type", "application/json");
  if (!["GET", "HEAD", "OPTIONS"].includes(method)) {
    headers.set("X-CSRF-TOKEN", await getCsrfRequestToken());
  }

  const response = await fetch(`${API_ROOT}${path}`, {
    ...options,
    method,
    headers,
    credentials: "same-origin",
    body: options.body === undefined ? undefined : JSON.stringify(options.body),
  });

  if (!response.ok) throw await normalizeApiError(response);
  if (response.status === 204) return undefined as T;
  return (await response.json()) as T;
}
