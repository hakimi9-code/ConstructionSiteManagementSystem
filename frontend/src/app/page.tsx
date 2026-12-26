"use client";

import Link from "next/link";
import { useEffect, useRef } from "react";

const modules = [
  { number: "01", title: "Companies", text: "A home for your organization, people, and membership." },
  { number: "02", title: "Projects", text: "Bring project identity, access, and delivery into view." },
  { number: "03", title: "Project operations", text: "A foundation for tasks, teams, materials, equipment, and finance." },
];

export default function DashboardPage() {
  const confirmationRedirectStarted = useRef(false);

  useEffect(() => {
    if (confirmationRedirectStarted.current) return;

    const { hash, search } = window.location;
    if (!hash.startsWith("#confirm-email?")) return;

    confirmationRedirectStarted.current = true;
    window.location.replace(`/confirm-email${search}${hash}`);
  }, []);

  return (
    <div className="dashboard-page">
      <section className="hero-panel">
        <div className="hero-copy">
          <div className="eyebrow"><span className="eyebrow-line" /> BUILT FOR THE WORK AHEAD</div>
          <h1>Make every site<br /><span>move with clarity.</span></h1>
          <p className="hero-description">One considered workspace for the people, projects, and daily decisions that keep construction moving.</p>
          <div className="hero-actions">
            <Link className="primary-link" href="/register">Get started <span aria-hidden="true">↗</span></Link>
            <Link className="secondary-link" href="/login">Sign in to your workspace</Link>
          </div>
        </div>
        <div aria-hidden="true" className="site-illustration">
          <div className="sun-disc" />
          <div className="crane crane-one"><i /><b /><span /></div>
          <div className="crane crane-two"><i /><b /><span /></div>
          <div className="building building-back"><i /><i /><i /><i /></div>
          <div className="building building-front"><i /><i /><i /><i /><i /><i /></div>
          <div className="ground-line" />
          <span className="illustration-caption">PLAN · BUILD · DELIVER</span>
        </div>
        <div className="hero-index"><span>01</span><span className="index-rule" /><span>03</span></div>
      </section>

      <section className="section-heading">
        <div><div className="eyebrow dark-eyebrow">A STRONGER FOUNDATION</div><h2>Everything starts with a clear picture.</h2></div>
        <p>Designed to grow around the way your teams actually work, from company setup to the details on site.</p>
      </section>

      <section aria-label="Platform areas" className="module-grid">
        {modules.map((module) => (
          <article className="module-card" key={module.number}>
            <div className="module-number">{module.number}</div>
            <div><h3>{module.title}</h3><p>{module.text}</p></div>
            <span aria-hidden="true" className="module-arrow">↗</span>
          </article>
        ))}
      </section>
      <div className="foundation-note"><span className="foundation-note-mark">i</span><p><strong>Frontend foundation</strong> — workspace data and operational screens will connect to the existing platform API as each feature is built.</p></div>
    </div>
  );
}
