import Link from "next/link";
import { RegisterForm } from "@/features/auth/register-form";

export default function RegisterPage() {
  return (
    <div className="auth-page">
      <div className="auth-card">
        <Link className="auth-brand" href="/"><span aria-hidden="true" className="brand-mark"><span /></span><strong>SiteLedger</strong></Link>
        <div className="eyebrow dark-eyebrow">START WITH A SOLID PLAN</div>
        <h1>Create your account.</h1>
        <p className="auth-intro">Set up your personal sign-in. You can create or join a company after the workspace features are connected.</p>
        <RegisterForm />
        <p className="auth-security">Account confirmation is handled by the platform. Registration does not sign you in.</p>
      </div>
    </div>
  );
}
