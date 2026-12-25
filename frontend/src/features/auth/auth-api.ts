import { apiRequest } from "@/lib/api/client";
import type { CurrentUser, RegisterResponse } from "@/features/auth/types";

export function signIn(email: string, password: string): Promise<void> {
  return apiRequest<void>("/auth/login", {
    method: "POST",
    body: { email, password },
  });
}

export function register(displayName: string, email: string, password: string): Promise<RegisterResponse> {
  return apiRequest<RegisterResponse>("/auth/register", {
    method: "POST",
    body: { displayName, email, password },
  });
}

export function getCurrentUser(): Promise<CurrentUser> {
  return apiRequest<CurrentUser>("/auth/me");
}

export function signOut(): Promise<void> {
  return apiRequest<void>("/auth/logout", { method: "POST" });
}
