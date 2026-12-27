"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import { useAuth } from "@/features/auth/auth-provider";
import { useCompanies } from "@/features/companies/company-provider";

export default function CompanyWorkspacePage() {
  const { companyId } = useParams<{ companyId: string }>();
  const { session, refreshUser } = useAuth();
  const {
    status,
    error,
    refreshCompanies,
    selectedCompanyId,
    selectedCompanyDetails,
    selectionStatus,
    selectCompany,
  } = useCompanies();
  const [routeError, setRouteError] = useState<{ companyId: string; message: string } | null>(null);
  const requestedCompanyId = useRef<string | null>(null);
  const needsSelection = session.status === "authenticated" && status === "ready" && selectionStatus === "ready" && selectedCompanyId !== companyId && routeError?.companyId !== companyId;

  useEffect(() => {
    if (session.status !== "authenticated" || status !== "ready" || selectionStatus !== "ready" || selectedCompanyId === companyId || routeError?.companyId === companyId || requestedCompanyId.current === companyId) return;
    requestedCompanyId.current = companyId;
    void Promise.resolve().then(() => selectCompany(companyId)).catch((cause: unknown) => {
      setRouteError({ companyId, message: cause instanceof Error ? cause.message : "This company workspace could not be opened." });
    });
  }, [companyId, routeError, selectedCompanyId, selectCompany, selectionStatus, session.status, status]);

  if (session.status === "loading") return <section aria-live="polite" className="company-page"><p role="status">Checking your sign-in…</p></section>;
  if (session.status === "unauthenticated") return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">COMPANY WORKSPACE</div><h1>Sign in to continue.</h1><p>This company workspace is available to authenticated members.</p><Link className="primary-link" href="/login">Sign in <span aria-hidden="true">↗</span></Link></section>;
  if (session.status === "error") return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">SESSION CHECK</div><h1>We couldn’t verify your session.</h1><p>{session.message}</p><button className="company-secondary-button" onClick={() => void refreshUser().catch(() => undefined)} type="button">Retry session check</button></section>;
  if (status === "loading" || selectionStatus === "loading" || needsSelection) return <section aria-live="polite" className="company-page"><p role="status">Loading company workspace…</p></section>;
  if (status === "error") return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">COMPANY WORKSPACE</div><h1>We couldn’t load your companies.</h1><p>{error}</p><button className="company-secondary-button" onClick={() => void refreshCompanies().catch(() => undefined)} type="button">Retry loading companies</button></section>;
  if (routeError?.companyId === companyId) return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">COMPANY WORKSPACE</div><h1>This workspace is unavailable.</h1><p>{routeError.message}</p><Link className="primary-link" href="/companies">Choose a company <span aria-hidden="true">↗</span></Link></section>;
  if (!selectedCompanyDetails || selectedCompanyDetails.id !== companyId) return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">COMPANY WORKSPACE</div><h1>This workspace is unavailable.</h1><p>This company is not available to your account.</p><Link className="primary-link" href="/companies">Choose a company <span aria-hidden="true">↗</span></Link></section>;

  const company = selectedCompanyDetails;
  return (
    <section className="company-page">
      <div className="company-workspace-heading">
        <div><div className="eyebrow dark-eyebrow">COMPANY WORKSPACE</div><h1>{company.name}</h1><p>{company.slug}</p></div>
        <Link className="company-secondary-link" href="/companies">Switch company</Link>
      </div>
      <div className="company-details-grid">
        <article className="company-detail-card"><span className="company-detail-label">CONTACT EMAIL</span><strong>{company.contactEmail}</strong></article>
        <article className="company-detail-card"><span className="company-detail-label">PHONE NUMBER</span><strong>{company.phoneNumber ?? "Not provided"}</strong></article>
        <article className="company-detail-card"><span className="company-detail-label">ADDRESS</span><strong>{company.address ?? "Not provided"}</strong></article>
        <article className="company-detail-card"><span className="company-detail-label">TIME ZONE</span><strong>{company.defaultTimeZone}</strong></article>
      </div>
      <section className="company-workspace-note company-project-entry"><div><div className="eyebrow dark-eyebrow">COMPANY PROJECTS</div><h2>Projects for {company.name}</h2><p>View and manage the projects that belong to this company. Project creation and access are handled inside this workspace.</p></div><Link className="company-secondary-link" href={`/companies/${encodeURIComponent(company.id)}/projects`}>View company projects <span aria-hidden="true">↗</span></Link></section>
      <section className="company-workspace-note"><div className="eyebrow dark-eyebrow">YOUR MEMBERSHIP</div><h2>Company workspace is ready.</h2><p>Your access is checked by SiteLedger whenever company data is requested.</p><div className="company-role-list">{company.currentUserMembershipRoleCodes.map((role) => <span className="company-role" key={role}>{role}</span>)}</div></section>
    </section>
  );
}
