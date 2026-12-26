"use client";

import Link from "next/link";
import { useEffect, useRef, useState } from "react";
import { ApiError } from "@/lib/api/errors";
import { useAuth } from "@/features/auth/auth-provider";

type ConfirmationState =
  | { status: "reading" }
  | { status: "confirming" }
  | { status: "confirmed"; message: string }
  | { status: "invalid" }
  | { status: "unavailable" };

const INVALID_LINK_MESSAGE = "This confirmation link is invalid, expired, or has already been used. If you still need to confirm, submit your email again from registration to request a fresh link.";

export default function ConfirmEmailPage() {
  const { confirmAddress } = useAuth();
  const [state, setState] = useState<ConfirmationState>({ status: "reading" });
  const started = useRef(false);

  useEffect(() => {
    if (started.current) return;
    started.current = true;

    void Promise.resolve().then(() => {
      const fragment = window.location.hash;
      window.history.replaceState(window.history.state, "", `${window.location.pathname}${window.location.search}`);

      const fragmentPrefix = "#confirm-email?";
      if (!fragment.startsWith(fragmentPrefix)) {
        setState({ status: "invalid" });
        return;
      }

      const parameters = new URLSearchParams(fragment.slice(fragmentPrefix.length));
      const userId = parameters.get("userId");
      const token = parameters.get("token");
      if (!userId || !token || token.length > 4096) {
        setState({ status: "invalid" });
        return;
      }

      setState({ status: "confirming" });
      return confirmAddress(userId, token).then(
        (result) => setState({ status: "confirmed", message: result.message }),
        (cause: unknown) => {
          if (cause instanceof ApiError && cause.status === 400) setState({ status: "invalid" });
          else setState({ status: "unavailable" });
        },
      );
    }).catch(() => setState({ status: "unavailable" }));
  }, [confirmAddress]);

  return (
    <div className="auth-page">
      <section aria-live="polite" className="auth-card confirmation-card">
        <Link className="auth-brand" href="/"><span aria-hidden="true" className="brand-mark"><span /></span><strong>SiteLedger</strong></Link>
        {state.status === "reading" || state.status === "confirming" ? (
          <>
            <div className="eyebrow dark-eyebrow">EMAIL CONFIRMATION</div>
            <h1>{state.status === "reading" ? "Preparing your link…" : "Confirming email…"}</h1>
            <p className="auth-intro">The confirmation token is being sent to the platform and has been removed from the address bar.</p>
            <div aria-label="Loading" className="auth-progress" role="status"><span /></div>
          </>
        ) : null}
        {state.status === "confirmed" ? (
          <>
            <div className="eyebrow dark-eyebrow">EMAIL CONFIRMED</div>
            <h1>Email confirmed successfully.</h1>
            <p className="auth-intro">{state.message}</p>
            <Link className="auth-confirm-link" href="/login">Continue to sign in <span aria-hidden="true">↗</span></Link>
          </>
        ) : null}
        {state.status === "invalid" ? (
          <>
            <div className="eyebrow dark-eyebrow">CONFIRMATION NOT COMPLETED</div>
            <h1>Confirmation link invalid or expired.</h1>
            <p className="auth-intro">{INVALID_LINK_MESSAGE}</p>
            <div className="confirmation-actions"><Link className="auth-confirm-link" href="/register">Request another link <span aria-hidden="true">↗</span></Link><Link className="auth-secondary-link" href="/login">Back to sign in</Link></div>
          </>
        ) : null}
        {state.status === "unavailable" ? (
          <>
            <div className="eyebrow dark-eyebrow">CONFIRMATION UNAVAILABLE</div>
            <h1>Network or server error.</h1>
            <p className="auth-intro">We couldn’t complete the confirmation request. The token was removed from the address bar before submitting. Check your connection, then reopen the confirmation link from your email.</p>
            <Link className="auth-secondary-link" href="/login">Back to sign in</Link>
          </>
        ) : null}
      </section>
    </div>
  );
}
