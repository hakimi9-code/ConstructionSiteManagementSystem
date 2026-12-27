"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useCallback, useEffect, useRef, useState, type FormEvent } from "react";
import { ArrowLeft, Save } from "lucide-react";
import { useAuth } from "@/features/auth/auth-provider";
import { useCompanies } from "@/features/companies/company-provider";
import { useProjects } from "@/features/projects/project-provider";
import { getProject, updateProject, type Project, type ProjectAccessMode, type ProjectStatus } from "@/features/projects/project-api";
import { ApiError } from "@/lib/api/errors";

type ProjectForm = { code: string; name: string; location: string; description: string; status: ProjectStatus; accessMode: ProjectAccessMode; currencyCode: string; timeZone: string };
const statuses: ProjectStatus[] = ["Active", "Paused", "Completed", "Archived"];
const accessModes: ProjectAccessMode[] = ["AssignedMembers", "CompanyMembers"];

function fieldError(error: ApiError | null, field: string) {
  return error ? Object.entries(error.fieldErrors).find(([key]) => key.toLowerCase() === field.toLowerCase())?.[1]?.[0] ?? null : null;
}

function asForm(project: Project): ProjectForm {
  return { code: project.code, name: project.name, location: project.location ?? "", description: project.description ?? "", status: project.status, accessMode: project.accessMode, currencyCode: project.currencyCode, timeZone: project.timeZone };
}

export default function ProjectDetailPage() {
  const { companyId, projectId } = useParams<{ companyId: string; projectId: string }>();
  const { session, refreshUser } = useAuth();
  const { status: companyStatus, error: companyError, refreshCompanies, selectionStatus, selectionError, selectedCompany, selectedCompanyId, selectCompany } = useCompanies();
  const { selectedProjectId, selectProject } = useProjects();
  const [project, setProject] = useState<Project | null>(null);
  const [form, setForm] = useState<ProjectForm | null>(null);
  const [loading, setLoading] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [saveError, setSaveError] = useState<ApiError | null>(null);
  const [saving, setSaving] = useState(false);
  const [saved, setSaved] = useState(false);
  const loadRequestId = useRef(0);
  const requestedCompanyId = useRef<string | null>(null);
  const [routeError, setRouteError] = useState<{ companyId: string; message: string } | null>(null);

  useEffect(() => {
    if (session.status !== "authenticated" || companyStatus !== "ready" || selectionStatus !== "ready" || selectedCompanyId === companyId || requestedCompanyId.current === companyId || routeError?.companyId === companyId) return;
    requestedCompanyId.current = companyId;
    void Promise.resolve().then(() => selectCompany(companyId)).catch((cause: unknown) => {
      setRouteError({ companyId, message: cause instanceof Error ? cause.message : "This company workspace is unavailable." });
    });
  }, [companyId, companyStatus, routeError, selectCompany, selectedCompanyId, selectionStatus, session.status]);

  const load = useCallback(async () => {
    const requestId = ++loadRequestId.current;
    if (companyStatus !== "ready" || selectionStatus !== "ready" || selectedCompanyId !== companyId) return;
    if (!selectedCompanyId || !projectId) return;
    setLoading(true); setLoadError(null);
    try {
      const result = await getProject(selectedCompanyId, projectId);
      if (result.companyId !== selectedCompanyId) throw new ApiError("This project is unavailable.", 404);
      if (requestId !== loadRequestId.current) return;
      setProject(result); setForm(asForm(result));
      await selectProject(result.id);
    } catch (cause) {
      if (requestId === loadRequestId.current) {
        setProject(null); setForm(null);
        setLoadError(cause instanceof ApiError && (cause.status === 401 || cause.status === 404) ? "This project is unavailable in the selected company." : cause instanceof Error ? cause.message : "The project could not be loaded.");
      }
    } finally { if (requestId === loadRequestId.current) setLoading(false); }
  }, [companyId, companyStatus, projectId, selectProject, selectedCompanyId, selectionStatus]);

  useEffect(() => { void Promise.resolve().then(load); }, [load]);

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!selectedCompanyId || selectedCompanyId !== companyId || !project || !form || saving) return;
    setSaving(true); setSaveError(null); setSaved(false);
    try {
      const updated = await updateProject(selectedCompanyId, project.id, {
        code: form.code.trim(), name: form.name.trim(), location: form.location.trim() || null,
        description: form.description.trim() || null, status: form.status, accessMode: form.accessMode,
        currencyCode: form.currencyCode.trim(), timeZone: form.timeZone.trim(),
      });
      setProject(updated); setForm(asForm(updated)); setSaved(true);
      await selectProject(updated.id);
    } catch (cause) {
      setSaveError(cause instanceof ApiError ? cause : new ApiError("Project changes could not be saved. Check your connection and retry.", 0));
    } finally { setSaving(false); }
  }

  if (session.status === "loading") return <section className="project-page" aria-live="polite"><p role="status">Checking your sign-in…</p></section>;
  if (session.status === "unauthenticated") return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">PROJECT WORKSPACE</div><h1>Sign in to continue.</h1><p>Project details are available to authenticated members with backend access.</p><Link className="primary-link" href="/login">Sign in <span aria-hidden="true">↗</span></Link></section>;
  if (session.status === "error") return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">SESSION CHECK</div><h1>We couldn’t verify your session.</h1><p>{session.message}</p><button className="company-secondary-button" onClick={() => void refreshUser().catch(() => undefined)} type="button">Retry session check</button></section>;
  if (companyStatus === "loading" || selectionStatus === "loading") return <section className="project-page" aria-live="polite"><p role="status">Loading your company workspace…</p></section>;
  if (companyStatus === "error") return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">COMPANY WORKSPACE</div><h1>We couldn’t load your companies.</h1><p>{companyError ?? "The selected company could not be verified."}</p><button className="company-secondary-button" onClick={() => void refreshCompanies().catch(() => undefined)} type="button">Retry company loading</button></section>;
  if (routeError?.companyId === companyId || selectionError && selectedCompanyId !== companyId) return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">COMPANY WORKSPACE</div><h1>This company workspace is unavailable.</h1><p>{routeError?.companyId === companyId ? routeError.message : selectionError}</p><Link className="company-secondary-link" href="/companies">Choose a company</Link></section>;
  if (selectedCompanyId !== companyId) return <section className="project-page" aria-live="polite"><p role="status">Opening the selected company workspace…</p></section>;
  if (!selectedCompany) return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">PROJECT WORKSPACE</div><h1>Company workspace unavailable.</h1><p>This company is not available to your account.</p><Link className="primary-link" href="/companies">Choose a company <span aria-hidden="true">↗</span></Link></section>;
  if (loading) return <section className="project-page" aria-live="polite"><p role="status">Verifying project access…</p></section>;
  if (loadError || !project || !form) return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">PROJECT WORKSPACE</div><h1>This project is unavailable.</h1><p>{loadError ?? "Project details could not be loaded."}</p><div className="project-access-actions"><button className="company-secondary-button" onClick={() => void load()} type="button">Retry</button><Link className="company-secondary-link" href={`/companies/${encodeURIComponent(companyId)}/projects`}>Back to company projects</Link></div></section>;

  const created = new Intl.DateTimeFormat(undefined, { dateStyle: "long", timeZone: "UTC" }).format(new Date(project.createdAtUtc));
  const set = <K extends keyof ProjectForm>(key: K, value: ProjectForm[K]) => setForm((current) => current ? { ...current, [key]: value } : current);
  return <section className="project-page">
    <div className="project-heading"><div><div className="eyebrow dark-eyebrow">{selectedCompany.name.toUpperCase()} · PROJECT DETAILS</div><h1>{project.name}</h1><p>Review the workspace settings and update project information.</p></div><Link className="company-secondary-link" href={`/companies/${encodeURIComponent(companyId)}/projects`}><ArrowLeft size={14} aria-hidden="true" /> Company projects</Link></div>
    <div className="project-detail-banner"><div><span className="project-code">{project.code}</span><span className={`project-status project-status-${project.status.toLowerCase()}`}>{project.status}</span></div><p>{project.location ?? "Location not provided"}</p><span>Created {created}</span>{project.description && <p className="project-description">{project.description}</p>}</div>
    {selectedProjectId === project.id && <p className="project-selected-note" role="status">Selected project for {selectedCompany.name}</p>}
    {saved && <p className="company-success" role="status">Project changes saved successfully.</p>}
    {saveError && <div className="company-error" role="alert"><p>{saveError.status === 409 ? "That project code is already in use by another project in this company." : saveError.message}</p>{saveError.status === 404 && <p>You may not have permission to update this project, or it may no longer be available.</p>}</div>}
    <section className="company-panel project-edit-panel" aria-labelledby="project-settings-heading"><div className="eyebrow dark-eyebrow">WORKSPACE SETTINGS</div><h2 id="project-settings-heading">Project information</h2><p className="company-panel-intro">Changes are checked against your current company and project permissions.</p>
      <form className="project-form project-edit-form" onSubmit={(event) => void save(event)} noValidate>
        <label className="field-label" htmlFor="edit-project-code">Project code</label><input className="text-input" id="edit-project-code" maxLength={40} required value={form.code} onChange={(event) => set("code", event.target.value)} aria-invalid={Boolean(fieldError(saveError, "Code"))} />{fieldError(saveError, "Code") && <p className="field-error">{fieldError(saveError, "Code")}</p>}
        <label className="field-label" htmlFor="edit-project-name">Project name</label><input className="text-input" id="edit-project-name" maxLength={150} required value={form.name} onChange={(event) => set("name", event.target.value)} aria-invalid={Boolean(fieldError(saveError, "Name"))} />{fieldError(saveError, "Name") && <p className="field-error">{fieldError(saveError, "Name")}</p>}
        <label className="field-label" htmlFor="edit-project-location">Location <span className="company-optional">optional</span></label><input className="text-input" id="edit-project-location" maxLength={250} value={form.location} onChange={(event) => set("location", event.target.value)} />{fieldError(saveError, "Location") && <p className="field-error">{fieldError(saveError, "Location")}</p>}
        <label className="field-label" htmlFor="edit-project-description">Description <span className="company-optional">optional</span></label><textarea className="text-input project-textarea" id="edit-project-description" maxLength={500} value={form.description} onChange={(event) => set("description", event.target.value)} />{fieldError(saveError, "Description") && <p className="field-error">{fieldError(saveError, "Description")}</p>}
        <label className="field-label" htmlFor="edit-project-status">Status</label><select className="text-input" id="edit-project-status" value={form.status} onChange={(event) => set("status", event.target.value as ProjectStatus)}>{statuses.map((status) => <option key={status} value={status}>{status}</option>)}</select>
        <label className="field-label" htmlFor="edit-project-access">Project visibility</label><select className="text-input" id="edit-project-access" value={form.accessMode} onChange={(event) => set("accessMode", event.target.value as ProjectAccessMode)}>{accessModes.map((mode) => <option key={mode} value={mode}>{mode === "CompanyMembers" ? "All company members" : "Assigned project members"}</option>)}</select>
        <label className="field-label" htmlFor="edit-project-currency">Currency code</label><input className="text-input" id="edit-project-currency" maxLength={3} required value={form.currencyCode} onChange={(event) => set("currencyCode", event.target.value.toUpperCase())} aria-invalid={Boolean(fieldError(saveError, "CurrencyCode"))} />{fieldError(saveError, "CurrencyCode") && <p className="field-error">{fieldError(saveError, "CurrencyCode")}</p>}
        <label className="field-label" htmlFor="edit-project-timezone">Time zone</label><input className="text-input" id="edit-project-timezone" maxLength={100} required value={form.timeZone} onChange={(event) => set("timeZone", event.target.value)} aria-invalid={Boolean(fieldError(saveError, "TimeZone"))} />{fieldError(saveError, "TimeZone") && <p className="field-error">{fieldError(saveError, "TimeZone")}</p>}
        <button className="company-submit" disabled={saving} type="submit">{saving ? "Saving changes…" : "Save changes"}<Save size={15} aria-hidden="true" /></button>
      </form>
    </section>
  </section>;
}
