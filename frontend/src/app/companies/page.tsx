import Link from "next/link";

export default function CompaniesPage() {
  return (
    <section className="empty-workspace">
      <div className="eyebrow dark-eyebrow">COMPANY WORKSPACE</div>
      <h1>Companies</h1>
      <p>Company setup and membership screens will connect here. Sign in to use the existing backend account endpoints.</p>
      <Link className="primary-link" href="/login">Sign in <span aria-hidden="true">↗</span></Link>
    </section>
  );
}
