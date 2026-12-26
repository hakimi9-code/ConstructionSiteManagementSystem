"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { Eye, EyeOff } from "lucide-react";
import { useState, type FormEvent } from "react";
import { useAuth } from "@/features/auth/auth-provider";
import { ApiError } from "@/lib/api/errors";
import { Button } from "@/components/ui/button";

export function LoginForm() {
  const router = useRouter();
  const { login } = useAuth();
  const [pending, setPending] = useState(false);
  const [showPassword, setShowPassword] = useState(false);
  const [emailError, setEmailError] = useState<string | null>(null);
  const [passwordError, setPasswordError] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [showConfirmationHint, setShowConfirmationHint] = useState(false);

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setPending(true);
    setEmailError(null);
    setPasswordError(null);
    setError(null);
    setShowConfirmationHint(false);
    const formData = new FormData(event.currentTarget);
    const email = String(formData.get("email")).trim();
    const password = String(formData.get("password"));
    const emailInput = event.currentTarget.elements.namedItem("email");

    if (!email) {
      setEmailError("Enter the email address for your account.");
      setPending(false);
      return;
    }
    if (emailInput instanceof HTMLInputElement && emailInput.validity.typeMismatch) {
      setEmailError("Enter a valid email address.");
      setPending(false);
      return;
    }
    if (!password) {
      setPasswordError("Enter your password.");
      setPending(false);
      return;
    }

    try {
      await login(email, password);
      router.replace("/");
      router.refresh();
    } catch (cause) {
      if (cause instanceof ApiError && cause.status === 401) {
        setError("The email or password was not accepted. Check your details and try again.");
        setShowConfirmationHint(true);
      } else {
        setError(cause instanceof Error ? cause.message : "Sign-in could not be completed. Please try again.");
        setShowConfirmationHint(false);
      }
    } finally {
      setPending(false);
    }
  }

  return (
    <form className="auth-form" onSubmit={handleSubmit} noValidate>
      <label className="field-label" htmlFor="login-email">Work email</label>
      <input
        aria-describedby={emailError ? "login-email-error" : undefined}
        aria-invalid={emailError ? true : undefined}
        autoComplete="email"
        className="text-input"
        disabled={pending}
        id="login-email"
        maxLength={256}
        name="email"
        onChange={() => setEmailError(null)}
        required
        type="email"
      />
      {emailError && <p className="field-error" id="login-email-error">{emailError}</p>}

      <label className="field-label" htmlFor="login-password">Password</label>
      <div className="password-field">
        <input
          aria-describedby={passwordError ? "login-password-error" : undefined}
          aria-invalid={passwordError ? true : undefined}
          autoComplete="current-password"
          className="text-input"
          disabled={pending}
          id="login-password"
          name="password"
          onChange={() => setPasswordError(null)}
          required
          type={showPassword ? "text" : "password"}
        />
        <button
          aria-label={showPassword ? "Hide password" : "Show password"}
          aria-pressed={showPassword}
          className="password-toggle"
          disabled={pending}
          onClick={() => setShowPassword((visible) => !visible)}
          type="button"
        >
          {showPassword ? <EyeOff aria-hidden="true" size={16} /> : <Eye aria-hidden="true" size={16} />}
        </button>
      </div>
      {passwordError && <p className="field-error" id="login-password-error">{passwordError}</p>}
      {error && <p className="form-error" role="alert">{error}</p>}
      {showConfirmationHint && (
        <p className="field-hint">
          If you recently registered, confirm your email before signing in. To request a fresh confirmation email, return to <Link href="/register">registration</Link> and submit the same address.
        </p>
      )}
      <Button aria-busy={pending} className="w-full auth-submit" disabled={pending} type="submit">
        {pending ? "Signing in…" : "Sign in"}
      </Button>
      <p className="auth-switch">New to the platform? <Link href="/register">Create an account</Link></p>
    </form>
  );
}
