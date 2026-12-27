import { apiRequest } from "@/lib/api/client";

export type ProjectStatus = "Active" | "Paused" | "Completed" | "Archived";
export type ProjectAccessMode = "AssignedMembers" | "CompanyMembers";
export type ProjectTaskStatus = "Pending" | "InProgress" | "Completed";
export type ProjectPriority = "Low" | "Medium" | "High";
export type ProjectWorkerStatus = "Active" | "OnLeave" | "Unavailable" | "Terminated";
export type ProjectEquipmentStatus = "Available" | "InUse" | "UnderMaintenance" | "Retired";

export type Project = {
  id: string;
  companyId: string;
  code: string;
  name: string;
  location: string | null;
  description: string | null;
  status: ProjectStatus;
  accessMode: ProjectAccessMode;
  currencyCode: string;
  timeZone: string;
  createdAtUtc: string;
};

export type CreateProjectRequest = {
  code: string;
  name: string;
  location: string | null;
  description: string | null;
  accessMode: ProjectAccessMode;
  currencyCode: string;
  timeZone: string;
};

export type UpdateProjectRequest = CreateProjectRequest & { status: ProjectStatus };

export type ProjectTask = {
  id: string;
  companyId: string;
  projectId: string;
  title: string;
  description: string | null;
  priority: ProjectPriority;
  status: ProjectTaskStatus;
  dueAtUtc: string | null;
  assigneeCompanyMembershipId: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  completedAtUtc: string | null;
};

export type ProjectWorkersPage = { page: number; pageSize: number; totalCount: number; totalPages: number; workers: ProjectWorker[] };
export type ProjectWorker = { id: string; companyId: string; projectId: string; fullName: string; jobTitle: string; status: ProjectWorkerStatus; archivedAtUtc: string | null };
export type ProjectMaterialsPage = { page: number; pageSize: number; totalCount: number; totalPages: number; materials: ProjectMaterial[] };
export type ProjectMaterial = { id: string; companyId: string; projectId: string; name: string; currentQuantity: number; minimumQuantity: number; isLowStock: boolean; unitCode: string; currencyCode: string; isArchived: boolean };
export type ProjectEquipmentPage = { page: number; pageSize: number; totalCount: number; totalPages: number; equipment: ProjectEquipment[] };
export type ProjectEquipment = { id: string; companyId: string; projectId: string; name: string; status: ProjectEquipmentStatus; condition: string; activeWorkerId: string | null; archivedAtUtc: string | null };
export type ProjectFinancialCurrencyOverview = {
  currencyCode: string;
  totalRecordedExpenses: number;
  grossPayments: number;
  totalReversedPayments: number;
  netAmountPaid: number;
  outstandingBalance: number;
  expenseCount: number;
  paidExpenseCount: number;
  partiallyPaidExpenseCount: number;
  unpaidExpenseCount: number;
  reversedExpenseCount: number;
};
export type ProjectFinancialOverview = { fromDate: string | null; toDate: string | null; currencies: ProjectFinancialCurrencyOverview[] };

function projectPath(companyId: string, projectId?: string): `/companies/${string}/projects${string}` {
  const base = `/companies/${encodeURIComponent(companyId)}/projects`;
  return (projectId ? `${base}/${encodeURIComponent(projectId)}` : base) as `/companies/${string}/projects${string}`;
}

export function listProjects(companyId: string): Promise<Project[]> {
  return apiRequest<Project[]>(projectPath(companyId));
}

export function getProject(companyId: string, projectId: string): Promise<Project> {
  return apiRequest<Project>(projectPath(companyId, projectId));
}

export function createProject(companyId: string, request: CreateProjectRequest): Promise<Project> {
  return apiRequest<Project>(projectPath(companyId), { method: "POST", body: request });
}

export function updateProject(companyId: string, projectId: string, request: UpdateProjectRequest): Promise<Project> {
  return apiRequest<Project>(projectPath(companyId, projectId), { method: "PUT", body: request });
}

function modulePath(companyId: string, projectId: string, module: "tasks" | "workers" | "materials" | "equipment" | "financial-reports", query?: Record<string, string>): `/companies/${string}/projects/${string}/${string}${string}` {
  const path = `${projectPath(companyId, projectId)}/${module}`;
  const search = query ? new URLSearchParams(query).toString() : "";
  return `${path}${search ? `?${search}` : ""}` as `/companies/${string}/projects/${string}/${string}${string}`;
}

export function listProjectTasks(companyId: string, projectId: string, query?: Record<string, string>): Promise<ProjectTask[]> {
  return apiRequest<ProjectTask[]>(modulePath(companyId, projectId, "tasks", query));
}

export type ProjectTaskRequest = {
  title: string;
  description: string | null;
  priority: ProjectPriority;
  dueAtUtc: string | null;
  assigneeCompanyMembershipId: string | null;
};

export function createProjectTask(companyId: string, projectId: string, request: ProjectTaskRequest): Promise<ProjectTask> {
  return apiRequest<ProjectTask>(modulePath(companyId, projectId, "tasks"), { method: "POST", body: request });
}

export function updateProjectTask(companyId: string, projectId: string, taskId: string, request: ProjectTaskRequest): Promise<ProjectTask> {
  return apiRequest<ProjectTask>(`${modulePath(companyId, projectId, "tasks")}/${encodeURIComponent(taskId)}`, { method: "PUT", body: request });
}

export function startProjectTask(companyId: string, projectId: string, taskId: string): Promise<ProjectTask> {
  return apiRequest<ProjectTask>(`${modulePath(companyId, projectId, "tasks")}/${encodeURIComponent(taskId)}/start`, { method: "POST" });
}

export function completeProjectTask(companyId: string, projectId: string, taskId: string): Promise<ProjectTask> {
  return apiRequest<ProjectTask>(`${modulePath(companyId, projectId, "tasks")}/${encodeURIComponent(taskId)}/complete`, { method: "POST" });
}

export function listProjectWorkers(companyId: string, projectId: string, query: Record<string, string>): Promise<ProjectWorkersPage> {
  return apiRequest<ProjectWorkersPage>(modulePath(companyId, projectId, "workers", query));
}

export function listProjectMaterials(companyId: string, projectId: string, query: Record<string, string>): Promise<ProjectMaterialsPage> {
  return apiRequest<ProjectMaterialsPage>(modulePath(companyId, projectId, "materials", query));
}

export function listProjectEquipment(companyId: string, projectId: string, query: Record<string, string>): Promise<ProjectEquipmentPage> {
  return apiRequest<ProjectEquipmentPage>(modulePath(companyId, projectId, "equipment", query));
}

export function getProjectFinancialOverview(companyId: string, projectId: string): Promise<ProjectFinancialOverview> {
  return apiRequest<ProjectFinancialOverview>(modulePath(companyId, projectId, "financial-reports") + "/overview" as `/companies/${string}/projects/${string}/financial-reports/overview`);
}
