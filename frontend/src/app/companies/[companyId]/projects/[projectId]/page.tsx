"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useCallback, useEffect, useRef, useState, type FormEvent } from "react";
import { AlertTriangle, ArrowLeft, Boxes, CalendarClock, CircleDollarSign, ClipboardCheck, RefreshCw, Save, Users, Wrench } from "lucide-react";
import { useAuth } from "@/features/auth/auth-provider";
import { useCompanies } from "@/features/companies/company-provider";
import { useProjects } from "@/features/projects/project-provider";
import {
  getProject,
  getProjectFinancialOverview,
  listProjectEquipment,
  listProjectMaterials,
  listProjectTasks,
  listProjectWorkers,
  updateProject,
  type Project,
  type ProjectAccessMode,
  type ProjectEquipmentPage,
  type ProjectFinancialOverview,
  type ProjectMaterialsPage,
  type ProjectStatus,
  type ProjectTask,
} from "@/features/projects/project-api";
import { ApiError } from "@/lib/api/errors";

type ProjectForm = { code: string; name: string; location: string; description: string; status: ProjectStatus; accessMode: ProjectAccessMode; currencyCode: string; timeZone: string };
const statuses: ProjectStatus[] = ["Active", "Paused", "Completed", "Archived"];
const accessModes: ProjectAccessMode[] = ["AssignedMembers", "CompanyMembers"];

type Resource<T> = { status: "loading" } | { status: "ready"; data: T } | { status: "error"; message: string };
type WorkforceOverview = { total: number; active: number };
type InventoryOverview = { total: number; lowStockCount: number; lowStockItems: ProjectMaterialsPage["materials"] };
type EquipmentOverview = { total: number; maintenanceCount: number; maintenanceItems: ProjectEquipmentPage["equipment"] };

function loadingResource<T>(): Resource<T> { return { status: "loading" }; }

function resourceError(cause: unknown): string {
  return cause instanceof Error ? cause.message : "This project information could not be loaded.";
}

function formatCurrency(amount: number, currencyCode: string): string {
  try { return new Intl.NumberFormat(undefined, { style: "currency", currency: currencyCode }).format(amount); }
  catch { return `${amount.toLocaleString()} ${currencyCode}`; }
}

function SummaryCard({ label, value, detail, icon: Icon, status = "ready" }: { label: string; value: string | number; detail: string; icon: typeof ClipboardCheck; status?: Resource<unknown>["status"] }) {
  return <article className="overview-summary-card"><div className="overview-summary-top"><span>{label}</span><Icon size={17} aria-hidden="true" /></div><strong>{status === "loading" ? "Loading…" : status === "error" ? "Unavailable" : value}</strong><p>{status === "error" ? "Retry below to reload this section." : detail}</p></article>;
}

function SectionResourceState({ resource, label, onRetry }: { resource: Resource<unknown>; label: string; onRetry: () => void }) {
  if (resource.status === "loading") return <p className="overview-state" role="status">Loading {label.toLowerCase()}…</p>;
  if (resource.status === "error") return <div className="company-error" role="alert"><p>{resource.message}</p><button className="company-secondary-button" onClick={onRetry} type="button">Retry project overview</button></div>;
  return null;
}

function shortDate(value: string): string {
  return new Intl.DateTimeFormat(undefined, { dateStyle: "medium" }).format(new Date(value));
}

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
  const overviewRequestId = useRef(0);
  const contextVersion = useRef(0);
  const [tasks, setTasks] = useState<Resource<ProjectTask[]>>({ status: "loading" });
  const [workers, setWorkers] = useState<Resource<WorkforceOverview>>({ status: "loading" });
  const [materials, setMaterials] = useState<Resource<InventoryOverview>>({ status: "loading" });
  const [equipment, setEquipment] = useState<Resource<EquipmentOverview>>({ status: "loading" });
  const [financials, setFinancials] = useState<Resource<ProjectFinancialOverview>>({ status: "loading" });
  const requestedCompanyId = useRef<string | null>(null);
  const [routeError, setRouteError] = useState<{ companyId: string; message: string } | null>(null);

  useEffect(() => { contextVersion.current += 1; }, [companyId, projectId, selectedCompanyId]);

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

  const refreshOverview = useCallback(() => {
    const requestId = ++overviewRequestId.current;
    setTasks(loadingResource()); setWorkers(loadingResource()); setMaterials(loadingResource()); setEquipment(loadingResource()); setFinancials(loadingResource());
    if (companyStatus !== "ready" || selectionStatus !== "ready" || selectedCompanyId !== companyId) return;

    function track<T>(request: Promise<T>, setter: (resource: Resource<T>) => void) {
      void request.then((data) => {
        if (requestId === overviewRequestId.current) setter({ status: "ready", data });
      }).catch((cause: unknown) => {
        if (requestId === overviewRequestId.current) setter({ status: "error", message: resourceError(cause) });
      });
    }

    track(listProjectTasks(companyId, projectId), setTasks);
    track(Promise.all([
      listProjectWorkers(companyId, projectId, { page: "1", pageSize: "1" }),
      listProjectWorkers(companyId, projectId, { page: "1", pageSize: "1", status: "Active" }),
    ]).then(([all, active]) => ({ total: all.totalCount, active: active.totalCount })), setWorkers);
    track(Promise.all([
      listProjectMaterials(companyId, projectId, { page: "1", pageSize: "1" }),
      listProjectMaterials(companyId, projectId, { page: "1", pageSize: "5", lowStock: "true" }),
    ]).then(([all, lowStock]) => ({ total: all.totalCount, lowStockCount: lowStock.totalCount, lowStockItems: lowStock.materials })), setMaterials);
    track(Promise.all([
      listProjectEquipment(companyId, projectId, { page: "1", pageSize: "1" }),
      listProjectEquipment(companyId, projectId, { page: "1", pageSize: "5", status: "UnderMaintenance" }),
    ]).then(([all, maintenance]) => ({ total: all.totalCount, maintenanceCount: maintenance.totalCount, maintenanceItems: maintenance.equipment })), setEquipment);
    track(getProjectFinancialOverview(companyId, projectId), setFinancials);
  }, [companyId, companyStatus, projectId, selectedCompanyId, selectionStatus]);

  useEffect(() => { void Promise.resolve().then(refreshOverview); }, [refreshOverview]);

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!selectedCompanyId || selectedCompanyId !== companyId || !project || !form || saving) return;
    const requestContextVersion = contextVersion.current;
    const requestCompanyId = selectedCompanyId;
    setSaving(true); setSaveError(null); setSaved(false);
    try {
      const updated = await updateProject(requestCompanyId, project.id, {
        code: form.code.trim(), name: form.name.trim(), location: form.location.trim() || null,
        description: form.description.trim() || null, status: form.status, accessMode: form.accessMode,
        currencyCode: form.currencyCode.trim(), timeZone: form.timeZone.trim(),
      });
      if (requestContextVersion !== contextVersion.current) return;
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
  const taskList = tasks.status === "ready" ? tasks.data : [];
  const completedTasks = taskList.filter((task) => task.status === "Completed").length;
  const inProgressTasks = taskList.filter((task) => task.status === "InProgress").length;
  const pendingTasks = taskList.filter((task) => task.status === "Pending").length;
  const taskProgress = taskList.length > 0 ? Math.round((completedTasks / taskList.length) * 100) : 0;
  const tasksWithDates = taskList.filter((task) => task.status !== "Completed" && task.dueAtUtc).slice(0, 5);
  return <section className="project-page">
    <div className="project-heading"><div><div className="eyebrow dark-eyebrow">{selectedCompany.name.toUpperCase()} · PROJECT OVERVIEW</div><h1>{project.name}</h1><p>Project performance and workspace information for {selectedCompany.name}.</p></div><div className="project-heading-actions"><button className="project-refresh" onClick={refreshOverview} type="button"><RefreshCw size={14} aria-hidden="true" /> Refresh overview</button><Link className="company-secondary-link" href={`/companies/${encodeURIComponent(companyId)}/projects`}><ArrowLeft size={14} aria-hidden="true" /> Company projects</Link></div></div>
    <div className="project-detail-banner"><div><span className="project-code">{project.code}</span><span className={`project-status project-status-${project.status.toLowerCase()}`}>{project.status}</span></div><p>{project.location ?? "Location not provided"}</p><span>Created {created}</span>{project.description && <p className="project-description">{project.description}</p>}</div>
    <nav aria-label="Project navigation" className="project-dashboard-nav"><a href="#project-dashboard">Overview</a><Link href={`/companies/${encodeURIComponent(companyId)}/projects/${encodeURIComponent(projectId)}/tasks`}>Tasks</Link><a href="#project-settings-heading">Project settings</a></nav>
    <section aria-labelledby="project-dashboard-heading" className="project-dashboard" id="project-dashboard">
      <div className="project-dashboard-title"><div><div className="eyebrow dark-eyebrow">LIVE PROJECT SUMMARY</div><h2 id="project-dashboard-heading">Project overview</h2></div><p>Summaries below come from the project’s current backend records.</p></div>
      <div className="overview-summary-grid">
        <SummaryCard label="TASKS" value={tasks.status === "ready" ? taskList.length : 0} detail={tasks.status === "ready" ? `${completedTasks} completed · ${inProgressTasks} in progress` : "Task summary"} icon={ClipboardCheck} status={tasks.status} />
        <SummaryCard label="WORKERS" value={workers.status === "ready" ? workers.data.total : 0} detail={workers.status === "ready" ? `${workers.data.active} active` : "Worker summary"} icon={Users} status={workers.status} />
        <SummaryCard label="MATERIALS" value={materials.status === "ready" ? materials.data.total : 0} detail={materials.status === "ready" ? `${materials.data.lowStockCount} below minimum stock` : "Inventory summary"} icon={Boxes} status={materials.status} />
        <SummaryCard label="EQUIPMENT" value={equipment.status === "ready" ? equipment.data.total : 0} detail={equipment.status === "ready" ? `${equipment.data.maintenanceCount} under maintenance` : "Equipment summary"} icon={Wrench} status={equipment.status} />
        <SummaryCard label="FINANCIALS" value={financials.status === "ready" ? financials.data.currencies.reduce((total, item) => total + item.expenseCount, 0) : 0} detail={financials.status === "ready" ? financials.data.currencies.length === 0 ? "No recorded financial activity" : `${financials.data.currencies.length} currencies · totals below` : "Financial summary"} icon={CircleDollarSign} status={financials.status} />
      </div>
      <div className="overview-dashboard-grid">
        <section className="company-panel overview-panel" aria-labelledby="task-progress-heading">
          <div className="overview-panel-heading"><div><div className="eyebrow dark-eyebrow">WORK PLAN</div><h3 id="task-progress-heading">Task progress</h3></div><span className="overview-count-chip">{tasks.status === "ready" ? `${taskList.length} total` : ""}</span></div>
          <SectionResourceState resource={tasks} label="task progress" onRetry={refreshOverview} />
          {tasks.status === "ready" && (taskList.length === 0 ? <p className="overview-empty">No tasks have been recorded for this project.</p> : <>
            <div className="task-progress-copy"><strong>{taskProgress}%</strong><span>completed</span></div>
            <div aria-label={`${taskProgress}% of project tasks completed`} aria-valuemax={100} aria-valuemin={0} aria-valuenow={taskProgress} className="task-progress-track" role="progressbar"><span style={{ width: `${taskProgress}%` }} /></div>
            <div className="task-status-breakdown"><span><i className="task-dot task-dot-complete" />Completed <strong>{completedTasks}</strong></span><span><i className="task-dot task-dot-progress" />In progress <strong>{inProgressTasks}</strong></span><span><i className="task-dot task-dot-pending" />Pending <strong>{pendingTasks}</strong></span></div>
            <h4 className="overview-subheading"><CalendarClock size={15} aria-hidden="true" /> Open tasks with due dates</h4>
            {tasksWithDates.length === 0 ? <p className="overview-empty">No open tasks have due dates.</p> : <ul className="overview-list">{tasksWithDates.map((task) => <li key={task.id}><div><strong>{task.title}</strong><span>{task.priority} priority · {task.status === "InProgress" ? "In progress" : "Pending"}</span></div><time dateTime={task.dueAtUtc ?? undefined}>{task.dueAtUtc ? shortDate(task.dueAtUtc) : ""}</time></li>)}</ul>}
          </>)}
        </section>

        <section className="company-panel overview-panel" aria-labelledby="financial-overview-heading">
          <div className="overview-panel-heading"><div><div className="eyebrow dark-eyebrow">PROJECT FINANCE</div><h3 id="financial-overview-heading">Financial overview</h3></div><CircleDollarSign size={17} aria-hidden="true" /></div>
          <SectionResourceState resource={financials} label="financial overview" onRetry={refreshOverview} />
          {financials.status === "ready" && (financials.data.currencies.length === 0 ? <p className="overview-empty">No project expenses or payments have been recorded.</p> : <div className="financial-currency-list">{financials.data.currencies.map((currency) => <article className="financial-currency-card" key={currency.currencyCode}>
            <div className="financial-currency-heading"><strong>{currency.currencyCode}</strong><span>{currency.expenseCount} {currency.expenseCount === 1 ? "expense" : "expenses"}</span></div>
            <dl><div><dt>Recorded expenses</dt><dd>{formatCurrency(currency.totalRecordedExpenses, currency.currencyCode)}</dd></div><div><dt>Net paid</dt><dd>{formatCurrency(currency.netAmountPaid, currency.currencyCode)}</dd></div><div><dt>Outstanding</dt><dd>{formatCurrency(currency.outstandingBalance, currency.currencyCode)}</dd></div></dl>
            <p>{currency.paidExpenseCount} paid · {currency.partiallyPaidExpenseCount} partial · {currency.unpaidExpenseCount} unpaid</p>
          </article>)}</div>)}
        </section>

        <section className="company-panel overview-panel" aria-labelledby="materials-warning-heading">
          <div className="overview-panel-heading"><div><div className="eyebrow dark-eyebrow">INVENTORY WATCH</div><h3 id="materials-warning-heading">Low stock materials</h3></div><AlertTriangle size={17} aria-hidden="true" /></div>
          <SectionResourceState resource={materials} label="materials" onRetry={refreshOverview} />
          {materials.status === "ready" && (materials.data.lowStockCount === 0 ? <p className="overview-empty">No materials are currently below their minimum stock level.</p> : <><p className="overview-warning-intro">{materials.data.lowStockCount} {materials.data.lowStockCount === 1 ? "material is" : "materials are"} below the configured minimum.</p><ul className="overview-list">{materials.data.lowStockItems.map((material) => <li key={material.id}><div><strong>{material.name}</strong><span>On hand {material.currentQuantity.toLocaleString()} {material.unitCode} · minimum {material.minimumQuantity.toLocaleString()} {material.unitCode}</span></div><span className="overview-warning-tag">Low stock</span></li>)}</ul>{materials.data.lowStockCount > materials.data.lowStockItems.length && <p className="overview-footnote">Showing {materials.data.lowStockItems.length} of {materials.data.lowStockCount} low stock materials.</p>}</>)}
        </section>

        <section className="company-panel overview-panel" aria-labelledby="equipment-warning-heading">
          <div className="overview-panel-heading"><div><div className="eyebrow dark-eyebrow">EQUIPMENT WATCH</div><h3 id="equipment-warning-heading">Maintenance status</h3></div><Wrench size={17} aria-hidden="true" /></div>
          <SectionResourceState resource={equipment} label="equipment" onRetry={refreshOverview} />
          {equipment.status === "ready" && (equipment.data.maintenanceCount === 0 ? <p className="overview-empty">No equipment is currently marked under maintenance.</p> : <><p className="overview-warning-intro">{equipment.data.maintenanceCount} {equipment.data.maintenanceCount === 1 ? "asset is" : "assets are"} marked under maintenance.</p><ul className="overview-list">{equipment.data.maintenanceItems.map((asset) => <li key={asset.id}><div><strong>{asset.name}</strong><span>{asset.condition} condition</span></div><span className="overview-warning-tag">Under maintenance</span></li>)}</ul>{equipment.data.maintenanceCount > equipment.data.maintenanceItems.length && <p className="overview-footnote">Showing {equipment.data.maintenanceItems.length} of {equipment.data.maintenanceCount} assets.</p>}</>)}
        </section>
      </div>
    </section>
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
