import { apiRequest } from "@/lib/api/client";
import { clearCsrfRequestToken } from "@/lib/api/client";
import type {
  ConfirmEmailRequest,
  ConfirmEmailResponse,
  CurrentUser,
  LoginRequest,
  RegisterRequest,
  RegisterResponse,
} from "@/features/auth/types";

export function signIn(email: string, password: string): Promise<void> {
  const request: LoginRequest = { email, password };
  return apiRequest<void>("/auth/login", {
    method: "POST",
    body: request,
  }).then(() => clearCsrfRequestToken());
}

export function register(displayName: string, email: string, confirmEmail: string, password: string): Promise<RegisterResponse> {
  const request: RegisterRequest = { displayName, email, confirmEmail, password };
  return apiRequest<RegisterResponse>("/auth/register", {
    method: "POST",
    body: request,
  });
}

export function getCurrentUser(): Promise<CurrentUser> {
  return apiRequest<CurrentUser>("/auth/me");
}

export function confirmEmail(userId: string, token: string): Promise<{ message: string }> {
  const request: ConfirmEmailRequest = { userId, token };
  return apiRequest<ConfirmEmailResponse>("/auth/confirm-email", {
    method: "POST",
    body: request,
  }).then((result) => {
    clearCsrfRequestToken();
    return result;
  });
}

export async function signOut(): Promise<void> {
  await apiRequest<void>("/auth/logout", { method: "POST" });
  clearCsrfRequestToken();
}
