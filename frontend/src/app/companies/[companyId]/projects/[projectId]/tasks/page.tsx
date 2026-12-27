"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent } from "react";
import { ArrowLeft, CalendarClock, Check, CircleAlert, ClipboardList, Pencil, Play, Plus, RefreshCw, Users, X } from "lucide-react";
import { useAuth } from "@/features/auth/auth-provider";
import { useCompanies } from "@/features/companies/company-provider";
import { useProjects } from "@/features/projects/project-provider";
import {
  completeProjectTask,
  createProjectTask,
  listProjectTasks,
  listProjectWorkers,
  startProjectTask,
  updateProjectTask,
  type Project,
  type ProjectPriority,
  type ProjectTask,
  type ProjectTaskRequest,
  type ProjectTaskStatus,
  type ProjectWorkersPage,
} from "@/features/projects/project-api";
import { ApiError } from "@/lib/api/errors";

type TaskForm = { title: string; description: string; priority: ProjectPriority; dueAtLocal: string; clearAssignee: boolean };
type LoadState = "loading" | "ready" | "error";

const blankForm: TaskForm = { title: "", description: "", priority: "Medium", dueAtLocal: "", clearAssignee: false };
const taskStatuses: ProjectTaskStatus[] = ["Pending", "InProgress", "Completed"];
const priorities: ProjectPriority[] = ["Low", "Medium", "High"];

function localDateTime(value: string | null): string {
  if (!value) return "";
  const date = new Date(value);
  const pad = (part: number) => String(part).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

function displayDate(value: string | null): string {
  if (!value) return "No due date";
  return new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" }).format(new Date(value));
}

function taskErrorField(error: ApiError | null, field: string): string | null {
  if (!error) return null;
  return Object.entries(error.fieldErrors).find(([key]) => key.toLowerCase() === field.toLowerCase())?.[1]?.[0] ?? null;
}

function taskStatusLabel(status: ProjectTaskStatus): string {
  return status === "InProgress" ? "In progress" : status;
}

function toRequest(form: TaskForm, existingAssignee: string | null): ProjectTaskRequest {
  return {
    title: form.title.trim(),
    description: form.description.trim() || null,
    priority: form.priority,
    dueAtUtc: form.dueAtLocal ? new Date(form.dueAtLocal).toISOString() : null,
    assigneeCompanyMembershipId: form.clearAssignee ? null : existingAssignee,
  };
}

export default function ProjectTasksPage() {
  const { companyId, projectId } = useParams<{ companyId: string; projectId: string }>();
  const { session, refreshUser } = useAuth();
  const { status: companyStatus, error: companyError, refreshCompanies, selectionStatus, selectionError, selectedCompany, selectedCompanyId, selectCompany } = useCompanies();
  const { selectProject } = useProjects();
  const [project, setProject] = useState<Project | null>(null);
  const [projectStatus, setProjectStatus] = useState<LoadState>("loading");
  const [projectError, setProjectError] = useState<string | null>(null);
  const [tasks, setTasks] = useState<ProjectTask[]>([]);
  const [taskStatus, setTaskStatus] = useState<LoadState>("loading");
  const [taskError, setTaskError] = useState<string | null>(null);
  const [workers, setWorkers] = useState<ProjectWorkersPage | null>(null);
  const [workerStatus, setWorkerStatus] = useState<LoadState>("loading");
  const [workerError, setWorkerError] = useState<string | null>(null);
  const [statusFilter, setStatusFilter] = useState<ProjectTaskStatus | "All">("All");
  const [priorityFilter, setPriorityFilter] = useState<ProjectPriority | "All">("All");
  const [form, setForm] = useState<TaskForm>(blankForm);
  const [editingTask, setEditingTask] = useState<ProjectTask | null>(null);
  const [formError, setFormError] = useState<ApiError | null>(null);
  const [formPending, setFormPending] = useState(false);
  const [pendingTaskId, setPendingTaskId] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<string | null>(null);
  const [routeError, setRouteError] = useState<{ companyId: string; message: string } | null>(null);
  const requestedCompanyId = useRef<string | null>(null);
  const projectRequestId = useRef(0);
  const taskRequestId = useRef(0);
  const workerRequestId = useRef(0);
  const routeKey = `${companyId}:${projectId}:${selectedCompanyId ?? "none"}`;
  const activeRouteKey = useRef(routeKey);

  useEffect(() => {
    activeRouteKey.current = routeKey;
    projectRequestId.current += 1;
    taskRequestId.current += 1;
    workerRequestId.current += 1;
    void Promise.resolve().then(() => {
      setProject(null); setProjectStatus("loading"); setProjectError(null);
      setTasks([]); setTaskStatus("loading"); setTaskError(null);
      setWorkers(null); setWorkerStatus("loading"); setWorkerError(null);
      setEditingTask(null); setForm(blankForm); setFormError(null);
      setFormPending(false); setPendingTaskId(null); setFeedback(null);
    });
  }, [routeKey]);

  useEffect(() => {
    if (session.status !== "authenticated" || companyStatus !== "ready" || selectionStatus !== "ready" || selectedCompanyId === companyId || requestedCompanyId.current === companyId || routeError?.companyId === companyId) return;
    requestedCompanyId.current = companyId;
    void Promise.resolve().then(() => selectCompany(companyId)).catch((cause: unknown) => {
      setRouteError({ companyId, message: cause instanceof Error ? cause.message : "This company workspace is unavailable." });
    });
  }, [companyId, companyStatus, routeError, selectCompany, selectedCompanyId, selectionStatus, session.status]);

  const loadProject = useCallback(async () => {
    const requestId = ++projectRequestId.current;
    if (companyStatus !== "ready" || selectionStatus !== "ready" || selectedCompanyId !== companyId) return;
    setProjectStatus("loading"); setProjectError(null); setProject(null);
    try {
      const result = await selectProject(projectId);
      if (requestId !== projectRequestId.current) return;
      if (result.companyId !== companyId || result.id !== projectId) throw new ApiError("This project is unavailable in the selected company.", 404);
      setProject(result); setProjectStatus("ready");
    } catch (cause) {
      if (requestId === projectRequestId.current) {
        setProjectError(cause instanceof ApiError && (cause.status === 401 || cause.status === 404) ? "This project is unavailable in the selected company." : cause instanceof Error ? cause.message : "The project could not be loaded.");
        setProjectStatus("error");
      }
    }
  }, [companyId, companyStatus, projectId, selectProject, selectedCompanyId, selectionStatus]);

  useEffect(() => { void Promise.resolve().then(loadProject); }, [loadProject]);

  const loadTasks = useCallback(async () => {
    const requestId = ++taskRequestId.current;
    if (companyStatus !== "ready" || selectionStatus !== "ready" || selectedCompanyId !== companyId || project?.id !== projectId) return;
    setTaskStatus("loading"); setTaskError(null);
    try {
      const result = await listProjectTasks(companyId, projectId);
      if (requestId === taskRequestId.current) { setTasks(result); setTaskStatus("ready"); }
    } catch (cause) {
      if (requestId === taskRequestId.current) { setTaskError(cause instanceof Error ? cause.message : "Project tasks could not be loaded."); setTaskStatus("error"); }
    }
  }, [companyId, companyStatus, project?.id, projectId, selectedCompanyId, selectionStatus]);

  const loadWorkers = useCallback(async () => {
    const requestId = ++workerRequestId.current;
    if (companyStatus !== "ready" || selectionStatus !== "ready" || selectedCompanyId !== companyId || project?.id !== projectId) return;
    setWorkerStatus("loading"); setWorkerError(null);
    try {
      const result = await listProjectWorkers(companyId, projectId, { page: "1", pageSize: "100" });
      if (requestId === workerRequestId.current) { setWorkers(result); setWorkerStatus("ready"); }
    } catch (cause) {
      if (requestId === workerRequestId.current) { setWorkerError(cause instanceof Error ? cause.message : "The project worker roster could not be loaded."); setWorkerStatus("error"); }
    }
  }, [companyId, companyStatus, project?.id, projectId, selectedCompanyId, selectionStatus]);

  useEffect(() => { void Promise.resolve().then(loadTasks); }, [loadTasks]);
  useEffect(() => { void Promise.resolve().then(loadWorkers); }, [loadWorkers]);

  const visibleTasks = useMemo(() => tasks.filter((task) => (statusFilter === "All" || task.status === statusFilter) && (priorityFilter === "All" || task.priority === priorityFilter)), [priorityFilter, statusFilter, tasks]);
  const taskCounts = useMemo(() => ({ total: tasks.length, pending: tasks.filter((task) => task.status === "Pending").length, inProgress: tasks.filter((task) => task.status === "InProgress").length, completed: tasks.filter((task) => task.status === "Completed").length }), [tasks]);

  function startCreate() {
    setEditingTask(null); setForm(blankForm); setFormError(null); setFeedback(null);
    document.getElementById("task-form-heading")?.scrollIntoView({ behavior: "smooth", block: "start" });
  }

  function startEdit(task: ProjectTask) {
    setEditingTask(task);
    setForm({ title: task.title, description: task.description ?? "", priority: task.priority, dueAtLocal: localDateTime(task.dueAtUtc), clearAssignee: false });
    setFormError(null); setFeedback(null);
    document.getElementById("task-form-heading")?.scrollIntoView({ behavior: "smooth", block: "start" });
  }

  async function submitTask(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!project || selectedCompanyId !== companyId || formPending) return;
    if (editingTask?.assigneeCompanyMembershipId && form.clearAssignee && !window.confirm("Remove the current assignment from this task?")) return;
    const requestKey = routeKey;
    setFormPending(true); setFormError(null); setFeedback(null);
    try {
      const request = toRequest(form, editingTask?.assigneeCompanyMembershipId ?? null);
      const result = editingTask
        ? await updateProjectTask(companyId, projectId, editingTask.id, request)
        : await createProjectTask(companyId, projectId, request);
      if (activeRouteKey.current !== requestKey) return;
      taskRequestId.current += 1;
      setTaskStatus("ready");
      setTasks((current) => editingTask ? current.map((task) => task.id === result.id ? result : task) : [result, ...current]);
      setFeedback(editingTask ? "Task changes saved." : "Task created.");
      setEditingTask(null); setForm(blankForm);
    } catch (cause) {
      if (activeRouteKey.current === requestKey) setFormError(cause instanceof ApiError ? cause : new ApiError("The task could not be saved. Check your connection and retry.", 0));
    } finally { if (activeRouteKey.current === requestKey) setFormPending(false); }
  }

  async function transition(task: ProjectTask, action: "start" | "complete") {
    if (selectedCompanyId !== companyId || pendingTaskId) return;
    const requestKey = routeKey;
    setPendingTaskId(task.id); setFeedback(null);
    try {
      const result = action === "start"
        ? await startProjectTask(companyId, projectId, task.id)
        : await completeProjectTask(companyId, projectId, task.id);
      if (activeRouteKey.current !== requestKey) return;
      taskRequestId.current += 1;
      setTaskStatus("ready");
      setTasks((current) => current.map((item) => item.id === result.id ? result : item));
      setFeedback(action === "start" ? "Task started." : "Task completed.");
    } catch (cause) {
      if (activeRouteKey.current === requestKey) setFeedback(cause instanceof ApiError && cause.status === 409 ? "This task’s status changed. Refresh the task list and try again." : cause instanceof ApiError && cause.status === 404 ? "This task is unavailable in the selected project." : cause instanceof Error ? cause.message : "The task status could not be changed.");
    } finally { if (activeRouteKey.current === requestKey) setPendingTaskId(null); }
  }

  if (session.status === "loading") return <section className="project-page" aria-live="polite"><p role="status">Checking your sign-in…</p></section>;
  if (session.status === "unauthenticated") return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">PROJECT TASKS</div><h1>Sign in to continue.</h1><p>Task access is checked for authenticated project members.</p><Link className="primary-link" href="/login">Sign in <span aria-hidden="true">↗</span></Link></section>;
  if (session.status === "error") return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">SESSION CHECK</div><h1>We couldn’t verify your session.</h1><p>{session.message}</p><button className="company-secondary-button" onClick={() => void refreshUser().catch(() => undefined)} type="button">Retry session check</button></section>;
  if (companyStatus === "loading" || selectionStatus === "loading") return <section className="project-page" aria-live="polite"><p role="status">Loading your company workspace…</p></section>;
  if (companyStatus === "error") return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">COMPANY WORKSPACE</div><h1>We couldn’t load your companies.</h1><p>{companyError}</p><button className="company-secondary-button" onClick={() => void refreshCompanies().catch(() => undefined)} type="button">Retry company loading</button></section>;
  if (routeError?.companyId === companyId || selectionError && selectedCompanyId !== companyId) return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">COMPANY WORKSPACE</div><h1>This company workspace is unavailable.</h1><p>{routeError?.companyId === companyId ? routeError.message : selectionError}</p><Link className="company-secondary-link" href="/companies">Choose a company</Link></section>;
  if (selectedCompanyId !== companyId) return <section className="project-page" aria-live="polite"><p role="status">Opening the selected company workspace…</p></section>;
  if (!selectedCompany || projectStatus === "loading") return <section className="project-page" aria-live="polite"><p role="status">Verifying project access…</p></section>;
  if (projectStatus === "error" || !project) return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">PROJECT TASKS</div><h1>This project is unavailable.</h1><p>{projectError}</p><Link className="company-secondary-link" href={`/companies/${encodeURIComponent(companyId)}/projects`}>Back to company projects</Link></section>;

  const hasExistingDueDate = Boolean(editingTask?.dueAtUtc);
  return <section className="project-page task-page">
    <div className="project-heading"><div><div className="eyebrow dark-eyebrow">{selectedCompany.name.toUpperCase()} · {project.name.toUpperCase()}</div><h1>Project tasks</h1><p>Create, assign and track the work planned for this project.</p></div><div className="project-heading-actions"><Link className="company-secondary-link" href={`/companies/${encodeURIComponent(companyId)}/projects/${encodeURIComponent(projectId)}`}><ArrowLeft size={14} aria-hidden="true" /> Project overview</Link><button className="company-submit task-new-button" disabled={formPending} onClick={startCreate} type="button"><Plus size={15} aria-hidden="true" /> New task</button></div></div>
    {feedback && <p className="company-success" role="status">{feedback}</p>}
    <div className="task-count-grid" aria-label="Task counts">
      <article><span>ALL TASKS</span><strong>{taskStatus === "ready" ? taskCounts.total : taskStatus === "loading" ? "…" : "—"}</strong></article>
      <article><span>PENDING</span><strong>{taskStatus === "ready" ? taskCounts.pending : taskStatus === "loading" ? "…" : "—"}</strong></article>
      <article><span>IN PROGRESS</span><strong>{taskStatus === "ready" ? taskCounts.inProgress : taskStatus === "loading" ? "…" : "—"}</strong></article>
      <article><span>COMPLETED</span><strong>{taskStatus === "ready" ? taskCounts.completed : taskStatus === "loading" ? "…" : "—"}</strong></article>
    </div>
    <div className="task-management-grid">
      <section className="company-panel task-list-panel" aria-labelledby="task-list-heading">
        <div className="company-panel-heading"><div><div className="eyebrow dark-eyebrow">PROJECT WORK PLAN</div><h2 id="task-list-heading">Tasks</h2></div><button aria-label="Refresh task list" className="project-refresh" disabled={taskStatus === "loading"} onClick={() => void loadTasks()} type="button"><RefreshCw size={14} aria-hidden="true" /> Refresh</button></div>
        <div className="task-filter-row"><label htmlFor="task-status-filter">Status<select className="text-input" id="task-status-filter" value={statusFilter} onChange={(event) => setStatusFilter(event.target.value as ProjectTaskStatus | "All")}><option value="All">All statuses</option>{taskStatuses.map((status) => <option key={status} value={status}>{taskStatusLabel(status)}</option>)}</select></label><label htmlFor="task-priority-filter">Priority<select className="text-input" id="task-priority-filter" value={priorityFilter} onChange={(event) => setPriorityFilter(event.target.value as ProjectPriority | "All")}><option value="All">All priorities</option>{priorities.map((priority) => <option key={priority} value={priority}>{priority}</option>)}</select></label></div>
        {taskStatus === "loading" ? <div className="company-loading" role="status"><div className="auth-progress"><span /></div>Loading project tasks…</div> : taskStatus === "error" ? <div className="company-error" role="alert"><p>{taskError}</p><button className="company-secondary-button" onClick={() => void loadTasks()} type="button">Retry loading tasks</button></div> : tasks.length === 0 ? <div className="company-empty"><span className="company-empty-mark"><ClipboardList size={17} aria-hidden="true" /></span><h3>No tasks yet</h3><p>Tasks created here will belong to {project.name} in {selectedCompany.name}.</p><button className="company-secondary-button" onClick={startCreate} type="button">Create the first task</button></div> : visibleTasks.length === 0 ? <p className="overview-empty task-filter-empty">No tasks match these filters.</p> : <div className="task-list">{visibleTasks.map((task) => <article className="task-card" key={task.id}>
          <div className="task-card-heading"><div><h3>{task.title}</h3><span className={`project-status project-status-${task.status.toLowerCase()}`}>{taskStatusLabel(task.status)}</span></div><span className={`task-priority task-priority-${task.priority.toLowerCase()}`}>{task.priority}</span></div>
          {task.description && <p className="task-description">{task.description}</p>}
          <div className="task-card-meta"><span><CalendarClock size={14} aria-hidden="true" />{displayDate(task.dueAtUtc)}</span><span><Users size={14} aria-hidden="true" />{task.assigneeCompanyMembershipId ? "Assigned team member" : "Unassigned"}</span></div>
          <div className="task-card-actions"><button className="company-secondary-button" disabled={formPending} onClick={() => startEdit(task)} type="button"><Pencil size={13} aria-hidden="true" /> Edit</button>{task.status === "Pending" && <button className="company-secondary-button" disabled={Boolean(pendingTaskId)} onClick={() => void transition(task, "start")} type="button"><Play size={13} aria-hidden="true" />{pendingTaskId === task.id ? "Starting…" : "Start task"}</button>}{task.status === "InProgress" && <button className="company-submit task-complete-button" disabled={Boolean(pendingTaskId)} onClick={() => void transition(task, "complete")} type="button"><Check size={13} aria-hidden="true" />{pendingTaskId === task.id ? "Completing…" : "Complete task"}</button>}</div>
        </article>)}</div>}
      </section>
      <aside className="task-side-column">
        <section className="company-panel task-form-panel" aria-labelledby="task-form-heading"><div className="eyebrow dark-eyebrow">TASK DETAILS</div><div className="task-form-heading-row"><h2 id="task-form-heading">{editingTask ? "Edit task" : "Create a task"}</h2>{editingTask && <button aria-label="Cancel task editing" className="icon-button" onClick={() => { setEditingTask(null); setForm(blankForm); setFormError(null); }} type="button"><X size={15} aria-hidden="true" /></button>}</div>
          {formError && <div className="company-error" role="alert"><p>{formError.status === 409 ? "The task changed before the request completed. Refresh and try again." : formError.status === 404 ? "This project is unavailable or your account cannot manage its tasks. Ask a project manager to check your project access." : formError.message}</p></div>}
          {hasExistingDueDate && <p className="task-contract-note"><CircleAlert size={14} aria-hidden="true" />If this existing due date has passed, the backend will reject the update. Clear it or choose a future date before saving.</p>}
          <form className="project-form task-form" onSubmit={(event) => void submitTask(event)}>
            <label className="field-label" htmlFor="task-title">Task title</label><input autoComplete="off" className="text-input" id="task-title" maxLength={150} required value={form.title} onChange={(event) => setForm({ ...form, title: event.target.value })} aria-invalid={Boolean(taskErrorField(formError, "Title"))} aria-describedby={taskErrorField(formError, "Title") ? "task-title-error" : undefined} />{taskErrorField(formError, "Title") && <p className="field-error" id="task-title-error">{taskErrorField(formError, "Title")}</p>}
            <label className="field-label" htmlFor="task-description">Description <span className="company-optional">optional</span></label><textarea className="text-input project-textarea" id="task-description" maxLength={2000} value={form.description} onChange={(event) => setForm({ ...form, description: event.target.value })} aria-invalid={Boolean(taskErrorField(formError, "Description"))} aria-describedby={taskErrorField(formError, "Description") ? "task-description-error" : undefined} />{taskErrorField(formError, "Description") && <p className="field-error" id="task-description-error">{taskErrorField(formError, "Description")}</p>}
            <label className="field-label" htmlFor="task-priority">Priority</label><select className="text-input" id="task-priority" required value={form.priority} onChange={(event) => setForm({ ...form, priority: event.target.value as ProjectPriority })} aria-invalid={Boolean(taskErrorField(formError, "Priority"))} aria-describedby={taskErrorField(formError, "Priority") ? "task-priority-error" : undefined}>{priorities.map((priority) => <option key={priority} value={priority}>{priority}</option>)}</select>{taskErrorField(formError, "Priority") && <p className="field-error" id="task-priority-error">{taskErrorField(formError, "Priority")}</p>}
            <label className="field-label" htmlFor="task-due-at">Due date and time <span className="company-optional">optional</span></label><input className="text-input" id="task-due-at" type="datetime-local" value={form.dueAtLocal} onChange={(event) => setForm({ ...form, dueAtLocal: event.target.value })} aria-invalid={Boolean(taskErrorField(formError, "DueAtUtc"))} aria-describedby={taskErrorField(formError, "DueAtUtc") ? "task-due-error" : undefined} />{taskErrorField(formError, "DueAtUtc") && <p className="field-error" id="task-due-error">{taskErrorField(formError, "DueAtUtc")}</p>}
            <div className="task-assignee-note"><Users size={15} aria-hidden="true" /><div><p>New worker assignment is unavailable because tasks require a company membership ID. The project worker directory uses separate worker IDs and provides no mapping. Existing assignees are preserved when editing.</p>{editingTask?.assigneeCompanyMembershipId && <label className="task-clear-assignee"><input checked={form.clearAssignee} onChange={(event) => setForm({ ...form, clearAssignee: event.target.checked })} type="checkbox" /> Remove the current assignment</label>}</div></div>
            <button className="company-submit" disabled={formPending} type="submit">{formPending ? (editingTask ? "Saving task…" : "Creating task…") : (editingTask ? "Save task changes" : "Create task")}<Plus size={15} aria-hidden="true" /></button>
          </form>
        </section>
        <section className="company-panel worker-roster-panel" aria-labelledby="worker-roster-heading"><div className="company-panel-heading"><div><div className="eyebrow dark-eyebrow">PROJECT DIRECTORY</div><h2 id="worker-roster-heading">Workers</h2></div><Users size={16} aria-hidden="true" /></div>
          {workerStatus === "loading" ? <p className="overview-state" role="status">Loading project workers…</p> : workerStatus === "error" ? <div className="company-error" role="alert"><p>{workerError}</p><button className="company-secondary-button" onClick={() => void loadWorkers()} type="button">Retry workers</button></div> : workers && workers.totalCount === 0 ? <p className="overview-empty">No project workers have been added.</p> : workers && <><p className="worker-roster-count">{workers.totalCount} {workers.totalCount === 1 ? "project worker" : "project workers"} in this directory.</p><ul className="worker-roster-list">{workers.workers.slice(0, 8).map((worker) => <li key={worker.id}><strong>{worker.fullName}</strong><span>{worker.jobTitle} · {worker.status}</span></li>)}</ul>{workers.totalCount > workers.workers.length && <p className="overview-footnote">Showing {workers.workers.length} of {workers.totalCount} workers.</p>}</>}
        </section>
      </aside>
    </div>
  </section>;
}
