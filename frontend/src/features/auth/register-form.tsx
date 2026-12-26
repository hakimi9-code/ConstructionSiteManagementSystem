"use client";

import Link from "next/link";
import { Eye, EyeOff } from "lucide-react";
import { useState, type FormEvent } from "react";
import { register } from "@/features/auth/auth-api";
import { ApiError, type ApiFieldErrors } from "@/lib/api/errors";
import { Button } from "@/components/ui/button";

type RegistrationFields = "displayName" | "email" | "confirmEmail" | "password";
type RegistrationErrors = Partial<Record<RegistrationFields, string>>;

function validateRegistration(displayName: string, email: string, confirmEmail: string, password: string): RegistrationErrors {
  const errors: RegistrationErrors = {};
  if (!displayName) errors.displayName = "Enter your name.";
  else if (displayName.length > 150) errors.displayName = "Your name must be 150 characters or fewer.";
  if (!email) errors.email = "Enter your email address.";
  else if (email.length > 256) errors.email = "Your email address must be 256 characters or fewer.";
  if (!confirmEmail) errors.confirmEmail = "Enter your email address again.";
  else if (email.toLowerCase() !== confirmEmail.toLowerCase()) errors.confirmEmail = "The email addresses do not match.";
  if (!password) errors.password = "Enter a password.";
  else if (password.length < 12) errors.password = "Use at least 12 characters.";
  else if (new Set(password.split("")).size < 4) errors.password = "Use at least 4 different characters.";
  else if (!/\p{Nd}/u.test(password)) errors.password = "Add at least one number.";
  else if (!/\p{Ll}/u.test(password)) errors.password = "Add at least one lowercase letter.";
  else if (!/\p{Lu}/u.test(password)) errors.password = "Add at least one uppercase letter.";
  return errors;
}

function registrationFieldErrors(fieldErrors: ApiFieldErrors): { fields: RegistrationErrors; summary: string | null } {
  const fields: RegistrationErrors = {};
  let summary: string | null = null;
  for (const [field, messages] of Object.entries(fieldErrors)) {
    const message = messages.join(" ");
    if (field === "displayName" || field === "email" || field === "confirmEmail" || field === "password") fields[field] = message;
    else summary = [summary, message].filter(Boolean).join(" ");
  }
  return { fields, summary };
}

export function RegisterForm() {
  const [pending, setPending] = useState(false);
  const [showPassword, setShowPassword] = useState(false);
  const [fieldErrors, setFieldErrors] = useState<RegistrationErrors>({});
  const [error, setError] = useState<string | null>(null);
  const [confirmationMessage, setConfirmationMessage] = useState<string | null>(null);
  const [submittedEmail, setSubmittedEmail] = useState("");
  const [registrationValues, setRegistrationValues] = useState({ displayName: "", email: "" });

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setPending(true);
    setError(null);
    setConfirmationMessage(null);
    const formData = new FormData(event.currentTarget);
    const displayName = String(formData.get("displayName")).trim();
    const email = String(formData.get("email")).trim();
    const confirmEmail = String(formData.get("confirmEmail")).trim();
    const password = String(formData.get("password"));
    setRegistrationValues({ displayName, email });
    const clientErrors = validateRegistration(displayName, email, confirmEmail, password);
    const emailInputs = [
      ["email", email],
      ["confirmEmail", confirmEmail],
    ] as const;
    for (const [field, value] of emailInputs) {
      const emailInput = event.currentTarget.elements.namedItem(field);
      if (value && emailInput instanceof HTMLInputElement) {
        const inputValue = emailInput.value;
        emailInput.value = value;
        if (emailInput.validity.typeMismatch) clientErrors[field] = "Enter a valid email address.";
        emailInput.value = inputValue;
      }
    }

    if (Object.keys(clientErrors).length > 0) {
      setFieldErrors(clientErrors);
      setPending(false);
      return;
    }

    setFieldErrors({});
    try {
      const result = await register(displayName, email, confirmEmail, password);
      setSubmittedEmail(email);
      setConfirmationMessage(result.message);
    } catch (cause) {
      if (cause instanceof ApiError) {
        const normalized = registrationFieldErrors(cause.fieldErrors);
        setFieldErrors(normalized.fields);
        setError(normalized.summary ?? (Object.keys(normalized.fields).length === 0
          ? "Registration could not be completed. Please check the information and try again."
          : null));
      } else {
        setError("Registration could not be completed. Check your connection and try again.");
      }
    } finally {
      setPending(false);
    }
  }

  function clearFieldError(field: RegistrationFields) {
    setFieldErrors((current) => ({ ...current, [field]: undefined }));
  }

  return (
    <form className="auth-form" onSubmit={handleSubmit} noValidate>
      {confirmationMessage ? (
        <section aria-live="polite" className="confirmation-required">
          <div aria-hidden="true" className="confirmation-icon">✉</div>
          <h2>Registration request received</h2>
          <p>Check the inbox and spam folder for <strong>{submittedEmail}</strong> for confirmation instructions.</p>
          <p className="confirmation-generic">A valid email format does not guarantee that the inbox exists. If your mail provider reports “Address not found” or “550 5.1.1”, correct the address below and submit again.</p>
          <p className="confirmation-server-message">{confirmationMessage}</p>
          <Button
            className="w-full"
            onClick={() => {
              setConfirmationMessage(null);
              setError(null);
            }}
            type="button"
            variant="outline"
          >
            Correct email address
          </Button>
          <Link className="auth-confirm-link" href="/login">Go to sign in <span aria-hidden="true">↗</span></Link>
        </section>
      ) : (
        <>
          <label className="field-label" htmlFor="register-display-name">Your name</label>
          <input
            aria-describedby={fieldErrors.displayName ? "register-display-name-error" : undefined}
            aria-invalid={fieldErrors.displayName ? true : undefined}
            autoComplete="name"
            className="text-input"
            defaultValue={registrationValues.displayName}
            disabled={pending}
            id="register-display-name"
            maxLength={150}
            name="displayName"
            onChange={() => clearFieldError("displayName")}
            required
          />
          {fieldErrors.displayName && <p className="field-error" id="register-display-name-error">{fieldErrors.displayName}</p>}

          <label className="field-label" htmlFor="register-email">Work email</label>
          <input
            aria-describedby={fieldErrors.email ? "register-email-error" : undefined}
            aria-invalid={fieldErrors.email ? true : undefined}
            autoComplete="email"
            className="text-input"
            defaultValue={registrationValues.email}
            disabled={pending}
            id="register-email"
            maxLength={256}
            name="email"
            onChange={() => clearFieldError("email")}
            required
            type="email"
          />
          {fieldErrors.email && <p className="field-error" id="register-email-error">{fieldErrors.email}</p>}

          <label className="field-label" htmlFor="register-confirm-email">Confirm work email</label>
          <input
            aria-describedby={fieldErrors.confirmEmail ? "register-confirm-email-error" : undefined}
            aria-invalid={fieldErrors.confirmEmail ? true : undefined}
            autoComplete="off"
            className="text-input"
            disabled={pending}
            id="register-confirm-email"
            maxLength={256}
            name="confirmEmail"
            onChange={() => clearFieldError("confirmEmail")}
            required
            type="email"
          />
          {fieldErrors.confirmEmail && <p className="field-error" id="register-confirm-email-error">{fieldErrors.confirmEmail}</p>}

          <label className="field-label" htmlFor="register-password">Password</label>
          <div className="password-field">
            <input
              aria-describedby={fieldErrors.password ? "register-password-error" : "register-password-hint"}
              aria-invalid={fieldErrors.password ? true : undefined}
              autoComplete="new-password"
              className="text-input"
              disabled={pending}
              id="register-password"
              name="password"
              onChange={() => clearFieldError("password")}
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
          {fieldErrors.password ? (
            <p className="field-error" id="register-password-error">{fieldErrors.password}</p>
          ) : (
            <p className="field-hint" id="register-password-hint">At least 12 characters, including upper and lowercase letters, a number, and 4 different characters.</p>
          )}
          {error && <p className="form-error" role="alert">{error}</p>}
          <Button aria-busy={pending} className="w-full auth-submit" disabled={pending} type="submit">
            {pending ? "Submitting request…" : "Continue"}
          </Button>
          <p className="auth-switch">Already have an account? <Link href="/login">Sign in</Link></p>
        </>
      )}
    </form>
  );
}
