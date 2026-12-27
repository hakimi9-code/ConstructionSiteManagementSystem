"use client";

import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { useCompanies } from "@/features/companies/company-provider";
import { useAuth } from "@/features/auth/auth-provider";
import { getProject, type Project } from "@/features/projects/project-api";

type ProjectContextValue = {
  selectedProject: Project | null;
  selectedProjectId: string | null;
  selectProject: (projectId: string) => Promise<Project>;
  clearSelectedProject: () => void;
};

const STORAGE_KEY = "siteledger:selected-project";
const ProjectContext = createContext<ProjectContextValue | null>(null);

function readStoredSelection(): { companyId: string; projectId: string } | null {
  try {
    const value = window.localStorage.getItem(STORAGE_KEY);
    if (!value) return null;
    const parsed: unknown = JSON.parse(value);
    if (typeof parsed !== "object" || parsed === null || !("companyId" in parsed) || !("projectId" in parsed)) return null;
    const { companyId, projectId } = parsed as { companyId: unknown; projectId: unknown };
    return typeof companyId === "string" && typeof projectId === "string" ? { companyId, projectId } : null;
  } catch { return null; }
}

function persistSelection(companyId: string | null, projectId: string | null) {
  try {
    if (companyId && projectId) window.localStorage.setItem(STORAGE_KEY, JSON.stringify({ companyId, projectId }));
    else window.localStorage.removeItem(STORAGE_KEY);
  } catch { /* Current page selection still works when storage is disabled. */ }
}

export function ProjectProvider({ children }: { children: ReactNode }) {
  const { selectedCompanyId } = useCompanies();
  const { session } = useAuth();
  const [selectedProject, setSelectedProject] = useState<Project | null>(null);
  const selectionRequest = useRef(0);
  const previousCompanyId = useRef<string | null>(null);
  const authenticatedUserId = session.status === "authenticated" ? session.user.id : null;

  const clearSelectedProject = useCallback(() => {
    selectionRequest.current += 1;
    setSelectedProject(null);
    persistSelection(null, null);
  }, []);

  const selectProject = useCallback(async (projectId: string): Promise<Project> => {
    if (!selectedCompanyId) throw new Error("Select a company before opening a project.");
    const request = ++selectionRequest.current;
    const project = await getProject(selectedCompanyId, projectId);
    if (request === selectionRequest.current && project.companyId === selectedCompanyId) {
      setSelectedProject(project);
      persistSelection(selectedCompanyId, project.id);
    }
    return project;
  }, [selectedCompanyId]);

  useEffect(() => {
    if (previousCompanyId.current !== selectedCompanyId) {
      const previousId = previousCompanyId.current;
      previousCompanyId.current = selectedCompanyId;
      selectionRequest.current += 1;
      setSelectedProject(null);
      if (previousId) persistSelection(null, null);
    }
    if (!selectedCompanyId || !authenticatedUserId) return;
    const stored = readStoredSelection();
    if (!stored || stored.companyId !== selectedCompanyId) {
      if (stored) persistSelection(null, null);
      return;
    }
    const request = ++selectionRequest.current;
    void getProject(selectedCompanyId, stored.projectId).then((project) => {
      if (request === selectionRequest.current && project.companyId === selectedCompanyId) setSelectedProject(project);
    }).catch(() => {
      if (request === selectionRequest.current) persistSelection(null, null);
    });
  }, [authenticatedUserId, selectedCompanyId]);

  const value = useMemo(() => ({ selectedProject, selectedProjectId: selectedProject?.id ?? null, selectProject, clearSelectedProject }), [selectedProject, selectProject, clearSelectedProject]);
  return <ProjectContext.Provider value={value}>{children}</ProjectContext.Provider>;
}

export function useProjects(): ProjectContextValue {
  const context = useContext(ProjectContext);
  if (!context) throw new Error("useProjects must be used within ProjectProvider.");
  return context;
}
