"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useState, type FormEvent } from "react";
import { signIn } from "@/features/auth/auth-api";
import { ApiError } from "@/lib/api/errors";
import { Button } from "@/components/ui/button";

export function LoginForm() {
  const router = useRouter();
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setPending(true);
    setError(null);
    const formData = new FormData(event.currentTarget);

    try {
      await signIn(String(formData.get("email")), String(formData.get("password")));
      router.replace("/");
      router.refresh();
    } catch (cause) {
      setError(cause instanceof ApiError && cause.status === 401
        ? "The email or password was not accepted. Check your details and try again."
        : cause instanceof Error ? cause.message : "Sign in could not be completed.");
    } finally {
      setPending(false);
    }
  }

  return (
    <form className="auth-form" onSubmit={handleSubmit}>
      <label className="field-label" htmlFor="email">Work email</label>
      <input className="text-input" autoComplete="email" id="email" name="email" type="email" required />
      <label className="field-label" htmlFor="password">Password</label>
      <input className="text-input" autoComplete="current-password" id="password" name="password" type="password" required />
      {error && <p className="form-error" role="alert">{error}</p>}
      <Button className="w-full" disabled={pending} type="submit">
        {pending ? "Signing in…" : "Sign in"}
      </Button>
      <p className="auth-switch">New to the platform? <Link href="/register">Create an account</Link></p>
    </form>
  );
}
