"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useCallback, useEffect, useRef, useState, type FormEvent } from "react";
import { ArrowRight, FolderKanban, Plus, RefreshCw } from "lucide-react";
import { useAuth } from "@/features/auth/auth-provider";
import { useCompanies } from "@/features/companies/company-provider";
import { useProjects } from "@/features/projects/project-provider";
import { createProject, listProjects, type Project, type ProjectAccessMode } from "@/features/projects/project-api";
import { ApiError } from "@/lib/api/errors";

type FormState = { code: string; name: string; location: string; description: string; accessMode: ProjectAccessMode; currencyCode: string; timeZone: string };
const initialForm: FormState = { code: "", name: "", location: "", description: "", accessMode: "AssignedMembers", currencyCode: "ETB", timeZone: "Africa/Addis_Ababa" };

function displayDate(value: string) {
  return new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeZone: "UTC" }).format(new Date(value));
}

function fieldError(error: ApiError | null, field: string) {
  return error ? Object.entries(error.fieldErrors).find(([key]) => key.toLowerCase() === field.toLowerCase())?.[1]?.[0] ?? null : null;
}

export default function ProjectsPage() {
  const { companyId } = useParams<{ companyId: string }>();
  const { session, refreshUser } = useAuth();
  const { status: companyStatus, error: companyError, refreshCompanies, selectionStatus, selectionError, selectedCompany, selectedCompanyId, selectCompany } = useCompanies();
  const { selectedProjectId, selectProject } = useProjects();
  const [projects, setProjects] = useState<Project[]>([]);
  const [loading, setLoading] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [form, setForm] = useState<FormState>(initialForm);
  const [submitError, setSubmitError] = useState<ApiError | null>(null);
  const [feedback, setFeedback] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);
  const [selectingId, setSelectingId] = useState<string | null>(null);
  const loadRequestId = useRef(0);
  const routeCompanyRef = useRef(companyId);
  const requestedCompanyId = useRef<string | null>(null);
  const [routeError, setRouteError] = useState<{ companyId: string; message: string } | null>(null);

  useEffect(() => { routeCompanyRef.current = companyId; }, [companyId]);

  useEffect(() => {
    if (session.status !== "authenticated" || companyStatus !== "ready" || selectionStatus !== "ready" || selectedCompanyId === companyId || requestedCompanyId.current === companyId || routeError?.companyId === companyId) return;
    requestedCompanyId.current = companyId;
    void Promise.resolve().then(() => selectCompany(companyId)).catch((cause: unknown) => {
      setRouteError({ companyId, message: cause instanceof Error ? cause.message : "This company workspace is unavailable." });
    });
  }, [companyId, companyStatus, routeError, selectCompany, selectedCompanyId, selectionStatus, session.status]);

  const load = useCallback(async () => {
    const requestId = ++loadRequestId.current;
    if (companyStatus !== "ready" || selectionStatus !== "ready" || selectedCompanyId !== companyId) {
      setProjects([]);
      setLoading(false);
      return;
    }
    if (!selectedCompanyId) { setProjects([]); setLoadError(null); setLoading(false); return; }
    setLoading(true);
    setLoadError(null);
    try {
      const result = await listProjects(selectedCompanyId);
      if (requestId === loadRequestId.current) setProjects(result);
    } catch (cause) {
      if (requestId === loadRequestId.current) setLoadError(cause instanceof Error ? cause.message : "Projects could not be loaded.");
    } finally {
      if (requestId === loadRequestId.current) setLoading(false);
    }
  }, [companyId, companyStatus, selectionStatus, selectedCompanyId]);

  useEffect(() => { void Promise.resolve().then(load); }, [load]);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!selectedCompanyId || selectedCompanyId !== companyId || submitting) return;
    const requestCompanyId = selectedCompanyId;
    setSubmitting(true); setSubmitError(null); setFeedback(null);
    try {
      const created = await createProject(requestCompanyId, {
        code: form.code.trim(), name: form.name.trim(), location: form.location.trim() || null,
        description: form.description.trim() || null, accessMode: form.accessMode,
        currencyCode: form.currencyCode.trim(), timeZone: form.timeZone.trim(),
      });
      if (routeCompanyRef.current !== requestCompanyId) return;
      setForm(initialForm);
      setFeedback(`${created.name} was created.`);
      setProjects((current) => [...current, created].sort((a, b) => a.code.localeCompare(b.code)));
      await selectProject(created.id);
    } catch (cause) {
      setSubmitError(cause instanceof ApiError ? cause : new ApiError("The project could not be created. Check your connection and try again.", 0));
    } finally { setSubmitting(false); }
  }

  async function choose(project: Project) {
    setSelectingId(project.id); setFeedback(null);
    try { await selectProject(project.id); setFeedback(`${project.name} is now your selected project.`); }
    catch (cause) { setFeedback(cause instanceof ApiError && cause.status === 404 ? "This project is no longer available in the selected company." : "The project could not be selected. Retry the request."); }
    finally { setSelectingId(null); }
  }

  if (session.status === "loading") return <section className="project-page" aria-live="polite"><p role="status">Checking your sign-in…</p></section>;
  if (session.status === "unauthenticated") return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">PROJECT WORKSPACE</div><h1>Sign in to manage projects.</h1><p>Project workspaces are available to authenticated company members.</p><Link className="primary-link" href="/login">Sign in <span aria-hidden="true">↗</span></Link></section>;
  if (session.status === "error") return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">SESSION CHECK</div><h1>We couldn’t verify your session.</h1><p>{session.message}</p><button className="company-secondary-button" onClick={() => void refreshUser().catch(() => undefined)} type="button">Retry session check</button></section>;
  if (companyStatus === "loading" || selectionStatus === "loading") return <section className="project-page" aria-live="polite"><p role="status">Loading your company workspace…</p></section>;
  if (companyStatus === "error") return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">COMPANY WORKSPACE</div><h1>We couldn’t load your companies.</h1><p>{companyError ?? "The selected company could not be verified."}</p><button className="company-secondary-button" onClick={() => void refreshCompanies().catch(() => undefined)} type="button">Retry company loading</button></section>;
  if (routeError?.companyId === companyId || selectionError && selectedCompanyId !== companyId) return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">COMPANY WORKSPACE</div><h1>This company workspace is unavailable.</h1><p>{routeError?.companyId === companyId ? routeError.message : selectionError}</p><Link className="company-secondary-link" href="/companies">Choose a company</Link></section>;
  if (selectedCompanyId !== companyId) return <section className="project-page" aria-live="polite"><p role="status">Opening the selected company workspace…</p></section>;
  if (!selectedCompany) return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">PROJECT WORKSPACE</div><h1>Company workspace unavailable.</h1><p>This company is not available to your account.</p><Link className="primary-link" href="/companies">Choose a company <span aria-hidden="true">↗</span></Link></section>;

  const activeCount = projects.filter((project) => project.status === "Active").length;
  const pausedCount = projects.filter((project) => project.status === "Paused").length;
  const completedCount = projects.filter((project) => project.status === "Completed").length;
  return <section className="project-page">
    <div className="project-heading"><div><div className="eyebrow dark-eyebrow">{selectedCompany.name.toUpperCase()} · PROJECT WORKSPACE</div><h1>Projects</h1><p>Manage project access and keep your company’s active work in one place.</p></div><Link className="company-secondary-link" href={`/companies/${encodeURIComponent(companyId)}`}>Company workspace</Link></div>
    <div className="project-summary" aria-label="Project summary">
      <article><span>VISIBLE PROJECTS</span><strong>{projects.length}</strong></article>
      <article><span>ACTIVE</span><strong>{activeCount}</strong></article>
      <article><span>PAUSED</span><strong>{pausedCount}</strong></article>
      <article><span>COMPLETED</span><strong>{completedCount}</strong></article>
    </div>
    {feedback && <p className="company-success" role="status">{feedback}</p>}
    <div className="project-layout">
      <section className="company-panel project-list-panel" aria-labelledby="project-list-heading">
        <div className="company-panel-heading"><div><div className="eyebrow dark-eyebrow">COMPANY PORTFOLIO</div><h2 id="project-list-heading">Your projects</h2></div><button aria-label="Refresh projects" className="project-refresh" disabled={loading} onClick={() => void load()} type="button"><RefreshCw size={15} aria-hidden="true" /> Refresh</button></div>
        {loading ? <div className="company-loading" role="status"><div className="auth-progress"><span /></div>Loading company projects…</div> : loadError ? <div className="company-error" role="alert"><p>{loadError}</p><button className="company-secondary-button" onClick={() => void load()} type="button">Retry</button></div> : projects.length === 0 ? <div className="company-empty"><span className="company-empty-mark"><FolderKanban size={17} aria-hidden="true" /></span><h3>No projects yet</h3><p>Create your first project for {selectedCompany.name}. Project visibility is controlled by company membership and project access rules.</p></div> : <div className="project-cards">{projects.map((project) => <article className={`project-card${selectedProjectId === project.id ? " project-card-selected" : ""}`} key={project.id}>
          <div className="project-card-top"><div className="project-code">{project.code}</div><span className={`project-status project-status-${project.status.toLowerCase()}`}>{project.status}</span></div>
          <h3>{project.name}</h3><p className="project-location">{project.location || "Location not provided"}</p>
          <div className="project-card-meta"><span>Created {displayDate(project.createdAtUtc)}</span><span>{project.currencyCode} · {project.accessMode === "CompanyMembers" ? "Company members" : "Assigned members"}</span></div>
          <div className="project-card-actions"><button className="company-secondary-button" disabled={selectingId === project.id || selectedProjectId === project.id} onClick={() => void choose(project)} type="button">{selectingId === project.id ? "Checking access…" : selectedProjectId === project.id ? "Selected" : "Select project"}</button><Link className="project-open-link" href={`/companies/${encodeURIComponent(companyId)}/projects/${encodeURIComponent(project.id)}`}>Open workspace <ArrowRight size={14} aria-hidden="true" /></Link></div>
        </article>)}</div>}
      </section>
      <section className="company-panel project-create-panel" aria-labelledby="create-project-heading">
        <div className="eyebrow dark-eyebrow">NEW WORKSPACE</div><h2 id="create-project-heading">Create a project</h2><p className="company-panel-intro">Set up the identity and access defaults. The backend verifies your company permissions and validates every field.</p>
        {submitError && <div className="company-error" role="alert"><p>{submitError.status === 409 ? "A project with this code already exists for this company." : submitError.message}</p>{submitError.status === 404 && <p>Your account may not have permission to create projects in this company.</p>}</div>}
        <form className="project-form" onSubmit={(event) => void submit(event)} noValidate>
          <label className="field-label" htmlFor="project-code">Project code</label><input className="text-input" id="project-code" maxLength={40} required value={form.code} onChange={(event) => setForm({ ...form, code: event.target.value })} aria-invalid={Boolean(fieldError(submitError, "Code"))} aria-describedby={fieldError(submitError, "Code") ? "project-code-error" : undefined} />{fieldError(submitError, "Code") && <p className="field-error" id="project-code-error">{fieldError(submitError, "Code")}</p>}
          <label className="field-label" htmlFor="project-name">Project name</label><input className="text-input" id="project-name" maxLength={150} required value={form.name} onChange={(event) => setForm({ ...form, name: event.target.value })} aria-invalid={Boolean(fieldError(submitError, "Name"))} aria-describedby={fieldError(submitError, "Name") ? "project-name-error" : undefined} />{fieldError(submitError, "Name") && <p className="field-error" id="project-name-error">{fieldError(submitError, "Name")}</p>}
          <label className="field-label" htmlFor="project-location">Location <span className="company-optional">optional</span></label><input className="text-input" id="project-location" maxLength={250} value={form.location} onChange={(event) => setForm({ ...form, location: event.target.value })} />{fieldError(submitError, "Location") && <p className="field-error">{fieldError(submitError, "Location")}</p>}
          <label className="field-label" htmlFor="project-description">Description <span className="company-optional">optional</span></label><textarea className="text-input project-textarea" id="project-description" maxLength={500} value={form.description} onChange={(event) => setForm({ ...form, description: event.target.value })} />{fieldError(submitError, "Description") && <p className="field-error">{fieldError(submitError, "Description")}</p>}
          <label className="field-label" htmlFor="project-access">Project visibility</label><select className="text-input" id="project-access" value={form.accessMode} onChange={(event) => setForm({ ...form, accessMode: event.target.value as ProjectAccessMode })}><option value="AssignedMembers">Assigned project members</option><option value="CompanyMembers">All company members</option></select>
          <label className="field-label" htmlFor="project-currency">Currency code</label><input className="text-input" id="project-currency" maxLength={3} required value={form.currencyCode} onChange={(event) => setForm({ ...form, currencyCode: event.target.value.toUpperCase() })} aria-invalid={Boolean(fieldError(submitError, "CurrencyCode"))} />{fieldError(submitError, "CurrencyCode") && <p className="field-error">{fieldError(submitError, "CurrencyCode")}</p>}
          <label className="field-label" htmlFor="project-timezone">Time zone</label><input className="text-input" id="project-timezone" maxLength={100} required value={form.timeZone} onChange={(event) => setForm({ ...form, timeZone: event.target.value })} aria-invalid={Boolean(fieldError(submitError, "TimeZone"))} />{fieldError(submitError, "TimeZone") && <p className="field-error">{fieldError(submitError, "TimeZone")}</p>}
          <button className="company-submit" disabled={submitting} type="submit">{submitting ? "Creating project…" : "Create project"}<Plus size={15} aria-hidden="true" /></button>
        </form>
      </section>
    </div>
  </section>;
}
