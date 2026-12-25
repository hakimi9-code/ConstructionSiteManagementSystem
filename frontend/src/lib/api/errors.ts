export type ApiFieldErrors = Record<string, string[]>;

export class ApiError extends Error {
  constructor(
    message: string,
    readonly status: number,
    readonly fieldErrors: ApiFieldErrors = {},
  ) {
    super(message);
    this.name = "ApiError";
  }
}

type ErrorPayload = {
  title?: unknown;
  detail?: unknown;
  error?: unknown;
  message?: unknown;
  errors?: unknown;
};

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null;
}

function readFieldErrors(value: unknown): ApiFieldErrors {
  if (!isRecord(value)) return {};

  return Object.fromEntries(
    Object.entries(value).flatMap(([field, messages]) => {
      if (!Array.isArray(messages)) return [];
      const strings = messages.filter((message): message is string => typeof message === "string");
      return strings.length > 0 ? [[field, strings]] : [];
    }),
  );
}

export async function normalizeApiError(response: Response): Promise<ApiError> {
  let payload: ErrorPayload = {};

  try {
    const body: unknown = await response.json();
    if (isRecord(body)) payload = body as ErrorPayload;
  } catch {
    // Some endpoints intentionally return an empty body, such as unauthorized responses.
  }

  const message = [payload.detail, payload.error, payload.message, payload.title].find(
    (value): value is string => typeof value === "string" && value.length > 0,
  );

  return new ApiError(
    message ?? `The request could not be completed (HTTP ${response.status}).`,
    response.status,
    readFieldErrors(payload.errors),
  );
}
