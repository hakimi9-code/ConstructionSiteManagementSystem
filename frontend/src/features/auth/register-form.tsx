"use client";

import Link from "next/link";
import { useState, type FormEvent } from "react";
import { register } from "@/features/auth/auth-api";
import { ApiError } from "@/lib/api/errors";
import { Button } from "@/components/ui/button";

export function RegisterForm() {
  const [pending, setPending] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setPending(true);
    setError(null);
    setMessage(null);
    const formData = new FormData(event.currentTarget);

    try {
      const result = await register(
        String(formData.get("displayName")),
        String(formData.get("email")),
        String(formData.get("password")),
      );
      setMessage(result.message);
    } catch (cause) {
      setError(cause instanceof ApiError
        ? [...Object.values(cause.fieldErrors).flat(), cause.message].join(" ")
        : "Registration could not be completed.");
    } finally {
      setPending(false);
    }
  }

  return (
    <form className="auth-form" onSubmit={handleSubmit}>
      <label className="field-label" htmlFor="displayName">Your name</label>
      <input className="text-input" autoComplete="name" id="displayName" maxLength={150} name="displayName" required />
      <label className="field-label" htmlFor="email">Work email</label>
      <input className="text-input" autoComplete="email" id="email" name="email" type="email" required />
      <label className="field-label" htmlFor="password">Password</label>
      <input className="text-input" autoComplete="new-password" id="password" minLength={12} name="password" type="password" required />
      <p className="field-hint">Use at least 12 characters. The server applies the full password policy.</p>
      {error && <p className="form-error" role="alert">{error}</p>}
      {message && <p className="form-success" role="status">{message}</p>}
      <Button className="w-full" disabled={pending} type="submit">
        {pending ? "Creating account…" : "Create account"}
      </Button>
      <p className="auth-switch">Already have an account? <Link href="/login">Sign in</Link></p>
    </form>
  );
}
