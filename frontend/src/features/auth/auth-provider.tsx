"use client";

import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useRef,
  useState,
  type ReactNode,
} from "react";
import { confirmEmail, getCurrentUser, signIn, signOut } from "@/features/auth/auth-api";
import { SESSION_EXPIRED_EVENT } from "@/lib/api/client";
import type { CurrentUser } from "@/features/auth/types";
import { ApiError } from "@/lib/api/errors";

export type AuthSession =
  | { status: "loading" }
  | { status: "authenticated"; user: CurrentUser }
  | { status: "unauthenticated" }
  | { status: "error"; message: string };

type AuthContextValue = {
  session: AuthSession;
  refreshUser: () => Promise<CurrentUser | null>;
  login: (email: string, password: string) => Promise<CurrentUser>;
  logout: () => Promise<void>;
  confirmAddress: (userId: string, token: string) => ReturnType<typeof confirmEmail>;
};

const AuthContext = createContext<AuthContextValue | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<AuthSession>({ status: "loading" });
  const sessionRequestId = useRef(0);

  const refreshUser = useCallback(async (): Promise<CurrentUser | null> => {
    const requestId = ++sessionRequestId.current;
    setSession({ status: "loading" });

    try {
      const user = await getCurrentUser();
      if (requestId === sessionRequestId.current) setSession({ status: "authenticated", user });
      return user;
    } catch (cause) {
      if (cause instanceof ApiError && cause.status === 401) {
        if (requestId === sessionRequestId.current) setSession({ status: "unauthenticated" });
        return null;
      }

      if (requestId === sessionRequestId.current) {
        setSession({
          status: "error",
          message: "We could not verify your session. Check your connection and try again.",
        });
      }
      throw cause;
    }
  }, []);

  const login = useCallback(async (email: string, password: string): Promise<CurrentUser> => {
    await signIn(email, password);
    const user = await refreshUser();
    if (!user) throw new Error("Sign-in was accepted, but the current session could not be verified. Please try again.");
    return user;
  }, [refreshUser]);

  const logout = useCallback(async (): Promise<void> => {
    await signOut();
    sessionRequestId.current += 1;
    setSession({ status: "unauthenticated" });
  }, []);

  useEffect(() => {
    const requestId = ++sessionRequestId.current;
    void getCurrentUser().then(
      (user) => {
        if (requestId === sessionRequestId.current) setSession({ status: "authenticated", user });
      },
      (cause: unknown) => {
        if (requestId !== sessionRequestId.current) return;
        if (cause instanceof ApiError && cause.status === 401) {
          setSession({ status: "unauthenticated" });
        } else {
          setSession({
            status: "error",
            message: "We could not verify your session. Check your connection and try again.",
          });
        }
      },
    );
  }, []);

  useEffect(() => {
    function handleExpiredSession() {
      sessionRequestId.current += 1;
      setSession({ status: "unauthenticated" });
    }
    window.addEventListener(SESSION_EXPIRED_EVENT, handleExpiredSession);
    return () => window.removeEventListener(SESSION_EXPIRED_EVENT, handleExpiredSession);
  }, []);

  useEffect(() => {
    function recheckWhenVisible() {
      if (document.visibilityState === "visible") void refreshUser().catch(() => undefined);
    }
    document.addEventListener("visibilitychange", recheckWhenVisible);
    return () => document.removeEventListener("visibilitychange", recheckWhenVisible);
  }, [refreshUser]);

  return (
    <AuthContext.Provider value={{ session, refreshUser, login, logout, confirmAddress: confirmEmail }}>
      {children}
    </AuthContext.Provider>
  );
}

export function useAuth(): AuthContextValue {
  const context = useContext(AuthContext);
  if (!context) throw new Error("useAuth must be used within AuthProvider.");
  return context;
}
