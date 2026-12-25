import Link from "next/link";
import { LoginForm } from "@/features/auth/login-form";

export default function LoginPage() {
  return (
    <div className="auth-page">
      <div className="auth-card">
        <Link className="auth-brand" href="/"><span aria-hidden="true" className="brand-mark"><span /></span><strong>SiteLedger</strong></Link>
        <div className="eyebrow dark-eyebrow">YOUR WORKSPACE AWAITS</div>
        <h1>Welcome back.</h1>
        <p className="auth-intro">Sign in with your account to continue to your construction workspace.</p>
        <LoginForm />
        <p className="auth-security">Your account is managed securely by the platform.</p>
      </div>
    </div>
  );
}
