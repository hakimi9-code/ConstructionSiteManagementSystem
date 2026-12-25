import type { Metadata } from "next";
import { AppShell } from "@/components/app-shell";
import "./globals.css";

export const metadata: Metadata = {
  title: "SiteLedger | Construction management",
  description: "A clear operational workspace for construction teams.",
};

export default function RootLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  return (
    <html lang="en" className="font-sans">
      <body><AppShell>{children}</AppShell></body>
    </html>
  );
}
