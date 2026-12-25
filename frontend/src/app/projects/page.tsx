import Link from "next/link";

export default function ProjectsPage() {
  return (
    <section className="empty-workspace">
      <div className="eyebrow dark-eyebrow">PROJECT WORKSPACE</div>
      <h1>Projects</h1>
      <p>Project selection and detail screens are part of the next frontend feature pass. No sample project data is shown here.</p>
      <Link className="primary-link" href="/login">Sign in <span aria-hidden="true">↗</span></Link>
    </section>
  );
}
