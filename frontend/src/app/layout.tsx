import type { Metadata } from "next";
import { AppShell } from "@/components/app-shell";
import { AuthProvider } from "@/features/auth/auth-provider";
import { CompanyProvider } from "@/features/companies/company-provider";
import { ProjectProvider } from "@/features/projects/project-provider";
import "./globals.css";

export const metadata: Metadata = {
  title: "SiteLedger | Construction management",
  description: "A clear operational workspace for construction teams.",
};

export default function RootLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  return (
    <html lang="en" className="font-sans">
      <body><AuthProvider><CompanyProvider><ProjectProvider><AppShell>{children}</AppShell></ProjectProvider></CompanyProvider></AuthProvider></body>
    </html>
  );
}
