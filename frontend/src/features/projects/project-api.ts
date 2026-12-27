import { apiRequest } from "@/lib/api/client";

export type ProjectStatus = "Active" | "Paused" | "Completed" | "Archived";
export type ProjectAccessMode = "AssignedMembers" | "CompanyMembers";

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
