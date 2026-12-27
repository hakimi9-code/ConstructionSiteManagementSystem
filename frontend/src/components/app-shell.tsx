"use client";

import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { useState } from "react";
import { ArrowUpRight, Building2, LayoutDashboard, FolderKanban, LogOut } from "lucide-react";
import { useAuth } from "@/features/auth/auth-provider";
import { useCompanies } from "@/features/companies/company-provider";
import { useProjects } from "@/features/projects/project-provider";

const navigation = [
  { label: "Overview", href: "/", icon: LayoutDashboard },
  { label: "Companies", href: "/companies", icon: Building2 },
];

export function AppShell({ children }: { children: React.ReactNode }) {
  const pathname = usePathname();
  const router = useRouter();
  const { session, refreshUser, logout } = useAuth();
  const { selectedCompany } = useCompanies();
  const { selectedProject } = useProjects();
  const companyHref = selectedCompany ? `/companies/${encodeURIComponent(selectedCompany.id)}` : null;
  const projectsHref = companyHref ? `${companyHref}/projects` : null;
  const tasksHref = projectsHref && selectedProject && selectedProject.companyId === selectedCompany?.id ? `${projectsHref}/${encodeURIComponent(selectedProject.id)}/tasks` : null;
  const [logoutPending, setLogoutPending] = useState(false);
  const [logoutError, setLogoutError] = useState<string | null>(null);
  const activeItem = navigation.find((item) => item.href === pathname || (item.href === "/companies" && pathname === "/companies"));
  const projectsActive = Boolean(projectsHref && pathname.startsWith(projectsHref));
  const tasksActive = Boolean(tasksHref && pathname === tasksHref);

  async function handleLogout() {
    setLogoutPending(true);
    setLogoutError(null);
    try {
      await logout();
      router.replace("/login");
      router.refresh();
    } catch {
      try {
        const user = await refreshUser();
        if (!user) {
        setLogoutError("The platform no longer recognizes this session. You are signed out.");
        router.replace("/login");
        router.refresh();
        } else {
          setLogoutError("Sign-out was not accepted. Your current session is still shown; try again.");
        }
      } catch {
        setLogoutError("Sign-out was not accepted. Your current session is still shown; try again.");
      }
    } finally {
      setLogoutPending(false);
    }
  }

  return (
    <div className="app-frame">
      <aside className="sidebar">
        <Link aria-label="SiteLedger home" className="brand-lockup" href="/">
          <span aria-hidden="true" className="brand-mark"><span /></span>
          <span><strong>SiteLedger</strong><small>CONSTRUCTION PLATFORM</small></span>
        </Link>
        <div className="workspace-label">WORKSPACE</div>
        <nav aria-label="Main navigation" className="side-nav">
          {navigation.map((item) => (
            <Link aria-current={activeItem?.href === item.href ? "page" : undefined} className={`nav-item${activeItem?.href === item.href ? " nav-item-active" : ""}`} href={item.href} key={item.label}>
              <span aria-hidden="true" className="nav-glyph"><item.icon size={15} strokeWidth={1.8} /></span>{item.label}
            </Link>
          ))}
          {selectedCompany && companyHref && projectsHref ? <div className="company-nav-group">
            <div className="workspace-label company-nav-label">SELECTED COMPANY</div>
            <Link aria-current={pathname === companyHref ? "page" : undefined} className={`nav-item company-nav-item${pathname === companyHref ? " nav-item-active" : ""}`} href={companyHref}>
              <span aria-hidden="true" className="nav-glyph"><Building2 size={15} strokeWidth={1.8} /></span><span className="company-nav-name">{selectedCompany.name}</span>
            </Link>
            <Link aria-current={projectsActive ? "page" : undefined} className={`nav-item company-nav-item${projectsActive ? " nav-item-active" : ""}`} href={projectsHref}>
              <span aria-hidden="true" className="nav-glyph"><FolderKanban size={15} strokeWidth={1.8} /></span>Projects
            </Link>
            {tasksHref ? <Link aria-current={tasksActive ? "page" : undefined} className={`nav-item company-nav-item${tasksActive ? " nav-item-active" : ""}`} href={tasksHref}>
              <span aria-hidden="true" className="nav-glyph"><FolderKanban size={15} strokeWidth={1.8} /></span>Tasks
            </Link> : null}
          </div> : null}
        </nav>
        <div className="sidebar-bottom">
          {session.status === "authenticated" ? (
            <div className="signed-in-card">
              <div className="signed-in-avatar" aria-hidden="true">{session.user.displayName.trim().charAt(0).toUpperCase()}</div>
              <div className="signed-in-identity"><strong>{session.user.displayName}</strong><span>{session.user.email}</span></div>
              <button aria-label="Sign out" className="icon-button" disabled={logoutPending} onClick={handleLogout} type="button"><LogOut aria-hidden="true" size={15} /></button>
            </div>
          ) : (
            <>
              <div className="sidebar-note"><span className="status-dot" />{session.status === "loading" ? "Checking session" : "Platform workspace"}</div>
              <Link className="sidebar-auth-link" href="/login">Sign in to your workspace <ArrowUpRight aria-hidden="true" size={14} /></Link>
            </>
          )}
        </div>
      </aside>
      <div className="main-column">
        <header className="topbar">
          <div className="breadcrumb"><span>Workspace</span><span aria-hidden="true">/</span><strong>{pathname.startsWith("/companies/") ? selectedCompany?.name ?? "Company workspace" : activeItem?.label ?? (pathname === "/confirm-email" ? "Email confirmation" : pathname === "/login" ? "Sign in" : pathname === "/register" ? "Create account" : "Workspace")}</strong></div>
          <div className="topbar-actions">
            <span className="environment-chip">PLATFORM</span>
            {session.status === "authenticated" && selectedCompany ? <Link className="topbar-company-link" href={`/companies/${encodeURIComponent(selectedCompany.id)}`}>{selectedCompany.name}</Link> : null}
            {session.status === "authenticated" ? <span className="topbar-user">{session.user.displayName}</span> : null}
            {session.status === "unauthenticated" ? <Link className="topbar-link" href="/login">Sign in</Link> : null}
            {session.status === "loading" ? <span className="session-status">Checking session…</span> : null}
            {session.status === "error" ? <button className="topbar-link" onClick={() => void refreshUser().catch(() => undefined)} type="button">Retry session check</button> : null}
            {session.status === "authenticated" ? <button className="topbar-link topbar-logout" disabled={logoutPending} onClick={handleLogout} type="button">{logoutPending ? "Signing out…" : "Sign out"}</button> : null}
          </div>
        </header>
        {(session.status === "error" || logoutError) && <div className="shell-alert" role="alert">{logoutError ?? (session.status === "error" ? session.message : "")}</div>}
        <main className="main-content">{children}</main>
      </div>
    </div>
  );
}
