import Link from "next/link";
import { ArrowUpRight, Building2, LayoutDashboard, FolderKanban } from "lucide-react";

const navigation = [
  { label: "Overview", href: "/", icon: LayoutDashboard, active: true },
  { label: "Companies", href: "/companies", icon: Building2 },
  { label: "Projects", href: "/projects", icon: FolderKanban },
];

export function AppShell({ children }: { children: React.ReactNode }) {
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
            <Link aria-current={item.active ? "page" : undefined} className={`nav-item${item.active ? " nav-item-active" : ""}`} href={item.href} key={item.label}>
              <span aria-hidden="true" className="nav-glyph"><item.icon size={15} strokeWidth={1.8} /></span>{item.label}
            </Link>
          ))}
        </nav>
        <div className="sidebar-bottom">
          <div className="sidebar-note"><span className="status-dot" />Platform foundation</div>
          <Link className="sidebar-auth-link" href="/login">Sign in to your workspace <ArrowUpRight aria-hidden="true" size={14} /></Link>
        </div>
      </aside>
      <div className="main-column">
        <header className="topbar">
          <div className="breadcrumb"><span>Workspace</span><span aria-hidden="true">/</span><strong>Overview</strong></div>
          <div className="topbar-actions"><span className="environment-chip">FOUNDATION</span><Link className="topbar-link" href="/login">Sign in</Link></div>
        </header>
        <main className="main-content">{children}</main>
      </div>
    </div>
  );
}
