"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useRef, useState, type FormEvent } from "react";
import { ApiError } from "@/lib/api/errors";
import { useAuth } from "@/features/auth/auth-provider";
import { useCompanies } from "@/features/companies/company-provider";
import { createCompany, type CompanyCreationRequest } from "@/features/companies/company-api";

type CompanyForm = { name: string; contactEmail: string; address: string; phoneNumber: string };
type SubmissionAttempt = { fingerprint: string; key: string };

const EMPTY_FORM: CompanyForm = { name: "", contactEmail: "", address: "", phoneNumber: "" };

function makeIdempotencyKey(): string {
  return crypto.randomUUID().toLowerCase();
}

function normalizeForm(form: CompanyForm): CompanyCreationRequest {
  return {
    name: form.name.trim(),
    contactEmail: form.contactEmail.trim().toLowerCase(),
    address: form.address.trim() || null,
    phoneNumber: form.phoneNumber.trim() || null,
  };
}

function fieldError(error: ApiError | null, field: string): string | null {
  if (!error) return null;
  const messages = Object.entries(error.fieldErrors).find(([name]) => name.toLowerCase() === field.toLowerCase())?.[1];
  return messages?.[0] ?? null;
}

export default function CompaniesPage() {
  const router = useRouter();
  const { session, refreshUser } = useAuth();
  const {
    companies,
    status,
    error,
    refreshCompanies,
    selectedCompanyId,
    selectCompany,
  } = useCompanies();
  const [form, setForm] = useState<CompanyForm>(EMPTY_FORM);
  const [creating, setCreating] = useState(false);
  const [submitError, setSubmitError] = useState<ApiError | null>(null);
  const [submitMessage, setSubmitMessage] = useState<string | null>(null);
  const [createdCompanyName, setCreatedCompanyName] = useState<string | null>(null);
  const [selectingCompanyId, setSelectingCompanyId] = useState<string | null>(null);
  const [selectionError, setSelectionError] = useState<string | null>(null);
  const attempt = useRef<SubmissionAttempt | null>(null);

  async function handleCreate(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (creating) return;

    const request = normalizeForm(form);
    const fingerprint = JSON.stringify(request);
    if (!attempt.current || attempt.current.fingerprint !== fingerprint) {
      attempt.current = { fingerprint, key: makeIdempotencyKey() };
    }

    setCreating(true);
    setSubmitError(null);
    setSubmitMessage(null);
    setCreatedCompanyName(null);
    try {
      const created = await createCompany(request, attempt.current.key);
      attempt.current = null;
      setForm(EMPTY_FORM);
      setCreatedCompanyName(created.name);
      setSubmitMessage(`${created.name} was created successfully. It is now available to select below.`);
      try {
        await refreshCompanies();
      } catch {
        setSubmitMessage(`${created.name} was created successfully, but the company list could not be refreshed.`);
      }
    } catch (cause) {
      if (cause instanceof ApiError) {
        if (cause.status === 409) attempt.current = null;
        setSubmitError(cause);
      }
      else setSubmitError(new ApiError("The company could not be created. Check your connection and retry.", 0));
    } finally {
      setCreating(false);
    }
  }

  async function handleSelect(companyId: string) {
    setSelectingCompanyId(companyId);
    setSelectionError(null);
    try {
      await selectCompany(companyId);
      router.push(`/companies/${encodeURIComponent(companyId)}`);
    } catch (cause) {
      setSelectionError(cause instanceof Error ? cause.message : "Company details could not be loaded.");
    } finally {
      setSelectingCompanyId(null);
    }
  }

  if (session.status === "loading") {
    return <section aria-live="polite" className="company-page"><p role="status">Checking your sign-in…</p></section>;
  }
  if (session.status === "unauthenticated") {
    return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">COMPANY WORKSPACE</div><h1>Sign in to view your companies.</h1><p>Your company list is available after signing in to SiteLedger.</p><Link className="primary-link" href="/login">Sign in <span aria-hidden="true">↗</span></Link></section>;
  }
  if (session.status === "error") {
    return <section className="company-page company-access"><div className="eyebrow dark-eyebrow">SESSION CHECK</div><h1>We couldn’t verify your session.</h1><p>{session.message}</p><button className="company-secondary-button" onClick={() => void refreshUser().catch(() => undefined)} type="button">Retry session check</button></section>;
  }

  return (
    <section className="company-page">
      <div className="company-page-heading">
        <div><div className="eyebrow dark-eyebrow">COMPANY WORKSPACE</div><h1>Your companies</h1><p>Choose a company to enter its workspace, or create one for your team.</p></div>
        <span className="company-count">{companies.length} {companies.length === 1 ? "company" : "companies"}</span>
      </div>

      <div className="company-onboarding-grid">
        <section aria-labelledby="company-list-heading" className="company-panel">
          <div className="company-panel-heading"><div><div className="eyebrow dark-eyebrow">YOUR MEMBERSHIPS</div><h2 id="company-list-heading">Company list</h2></div>{status !== "loading" && companies.length > 0 ? <span className="company-count">{companies.length} available</span> : null}</div>
          {status === "loading" ? <div aria-live="polite" className="company-loading" role="status"><span className="auth-progress"><span /></span>Loading companies…</div> : null}
          {status === "error" ? <div className="company-error" role="alert"><p>{error ?? "Companies could not be loaded."}</p><button className="company-secondary-button" onClick={() => void refreshCompanies().catch(() => undefined)} type="button">Retry loading companies</button></div> : null}
          {status === "ready" && companies.length === 0 ? <div className="company-empty"><span aria-hidden="true" className="company-empty-mark">＋</span><h3>No companies yet</h3><p>Create your first company to set up a workspace for your construction team.</p></div> : null}
          {status === "ready" && companies.length > 0 ? (
            <ul className="company-list">
              {companies.map((company) => {
                const selected = company.id === selectedCompanyId;
                return <li className={`company-list-item${selected ? " company-list-item-selected" : ""}`} key={company.id}>
                  <div className="company-list-copy"><span aria-hidden="true" className="company-list-icon">{company.name.trim().charAt(0).toUpperCase()}</span><div><h3>{company.name}</h3><p>{company.contactEmail}</p><div className="company-role-list">{company.membershipRoleCodes.map((role) => <span className="company-role" key={role}>{role}</span>)}</div></div></div>
                  <button className={selected ? "company-selected-button" : "company-select-button"} disabled={selectingCompanyId !== null} onClick={() => void handleSelect(company.id)} type="button">{selectingCompanyId === company.id ? "Opening…" : selected ? "Open workspace" : "Select company"}</button>
                </li>;
              })}
            </ul>
          ) : null}
          {selectionError ? <p className="company-error-inline" role="alert">{selectionError}</p> : null}
        </section>

        <section aria-labelledby="create-company-heading" className="company-panel company-create-panel">
          <div className="eyebrow dark-eyebrow">GET STARTED</div><h2 id="create-company-heading">Create a company</h2><p className="company-panel-intro">You’ll become the company owner and can invite your team after setup.</p>
          {createdCompanyName ? <div className="company-success" role="status">{submitMessage}</div> : null}
          {submitError ? <div className="company-error" role="alert"><p>{submitError.message}</p>{Object.keys(submitError.fieldErrors).length > 0 ? <ul>{Object.entries(submitError.fieldErrors).flatMap(([field, messages]) => messages.map((message, index) => <li key={`${field}-${index}`}>{message}</li>))}</ul> : null}</div> : null}
          <form className="company-form" onSubmit={handleCreate} noValidate>
            <label className="field-label" htmlFor="company-name">Company name <span aria-hidden="true">*</span></label>
            <input autoComplete="organization" className="text-input" disabled={creating} id="company-name" maxLength={150} onChange={(event) => { setForm({ ...form, name: event.target.value }); setSubmitError(null); }} required value={form.name} aria-invalid={Boolean(fieldError(submitError, "Name"))} aria-describedby={fieldError(submitError, "Name") ? "company-name-error" : undefined} />
            {fieldError(submitError, "Name") ? <p className="field-error" id="company-name-error">{fieldError(submitError, "Name")}</p> : null}
            <label className="field-label" htmlFor="company-contact-email">Contact email <span aria-hidden="true">*</span></label>
            <input autoComplete="email" className="text-input" disabled={creating} id="company-contact-email" maxLength={150} onChange={(event) => { setForm({ ...form, contactEmail: event.target.value }); setSubmitError(null); }} required type="email" value={form.contactEmail} aria-invalid={Boolean(fieldError(submitError, "ContactEmail"))} aria-describedby={fieldError(submitError, "ContactEmail") ? "company-contact-email-error" : undefined} />
            {fieldError(submitError, "ContactEmail") ? <p className="field-error" id="company-contact-email-error">{fieldError(submitError, "ContactEmail")}</p> : null}
            <label className="field-label" htmlFor="company-address">Address <span className="company-optional">Optional</span></label>
            <input autoComplete="street-address" className="text-input" disabled={creating} id="company-address" maxLength={250} onChange={(event) => { setForm({ ...form, address: event.target.value }); setSubmitError(null); }} value={form.address} aria-invalid={Boolean(fieldError(submitError, "Address"))} aria-describedby={fieldError(submitError, "Address") ? "company-address-error" : undefined} />
            {fieldError(submitError, "Address") ? <p className="field-error" id="company-address-error">{fieldError(submitError, "Address")}</p> : null}
            <label className="field-label" htmlFor="company-phone">Phone number <span className="company-optional">Optional</span></label>
            <input autoComplete="tel" className="text-input" disabled={creating} id="company-phone" maxLength={30} onChange={(event) => { setForm({ ...form, phoneNumber: event.target.value }); setSubmitError(null); }} type="tel" value={form.phoneNumber} aria-invalid={Boolean(fieldError(submitError, "PhoneNumber"))} aria-describedby={fieldError(submitError, "PhoneNumber") ? "company-phone-error" : undefined} />
            {fieldError(submitError, "PhoneNumber") ? <p className="field-error" id="company-phone-error">{fieldError(submitError, "PhoneNumber")}</p> : null}
            <button className="company-submit" disabled={creating} type="submit">{creating ? "Creating company…" : submitError ? "Retry company creation" : "Create company"}<span aria-hidden="true">↗</span></button>
          </form>
          <p className="company-owner-note">By creating a company, your account is assigned its Owner role by the platform.</p>
        </section>
      </div>
    </section>
  );
}
