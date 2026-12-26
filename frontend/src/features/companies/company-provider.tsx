"use client";

import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from "react";
import { ApiError } from "@/lib/api/errors";
import { useAuth } from "@/features/auth/auth-provider";
import { getCompanyDetails, listCompanies, type CompanyDetails, type CompanySummary } from "@/features/companies/company-api";

type CompanyLoadStatus = "loading" | "ready" | "error";
type SelectionStatus = "loading" | "ready";

type CompanyContextValue = {
  companies: CompanySummary[];
  status: CompanyLoadStatus;
  error: string | null;
  refreshCompanies: () => Promise<CompanySummary[]>;
  selectedCompanyId: string | null;
  selectedCompany: CompanySummary | null;
  selectedCompanyDetails: CompanyDetails | null;
  selectionStatus: SelectionStatus;
  selectionError: string | null;
  selectCompany: (companyId: string) => Promise<CompanyDetails>;
  clearSelectedCompany: () => void;
};

const SELECTED_COMPANY_KEY = "siteledger:selected-company-id";
const CompanyContext = createContext<CompanyContextValue | null>(null);

function readSelectedCompanyId(): string | null {
  try {
    return window.localStorage.getItem(SELECTED_COMPANY_KEY);
  } catch {
    return null;
  }
}

function persistSelectedCompanyId(companyId: string | null): void {
  try {
    if (companyId) window.localStorage.setItem(SELECTED_COMPANY_KEY, companyId);
    else window.localStorage.removeItem(SELECTED_COMPANY_KEY);
  } catch {
    // Selection remains available for the current page when storage is disabled.
  }
}

export function CompanyProvider({ children }: { children: ReactNode }) {
  const { session } = useAuth();
  const [companies, setCompanies] = useState<CompanySummary[]>([]);
  const [status, setStatus] = useState<CompanyLoadStatus>("loading");
  const [error, setError] = useState<string | null>(null);
  const [selectedCompanyId, setSelectedCompanyId] = useState<string | null>(null);
  const [selectedCompanyDetails, setSelectedCompanyDetails] = useState<CompanyDetails | null>(null);
  const [selectionStatus, setSelectionStatus] = useState<SelectionStatus>("loading");
  const [selectionError, setSelectionError] = useState<string | null>(null);
  const initializationId = useRef(0);
  const selectionRequestId = useRef(0);
  const authenticatedUserId = session.status === "authenticated" ? session.user.id : null;

  const refreshCompanies = useCallback(async (): Promise<CompanySummary[]> => {
    setStatus("loading");
    setError(null);
    try {
      const result = await listCompanies();
      setCompanies(result);
      setStatus("ready");
      return result;
    } catch (cause) {
      setStatus("error");
      setError(cause instanceof Error ? cause.message : "Companies could not be loaded.");
      throw cause;
    }
  }, []);

  const selectCompany = useCallback(async (companyId: string): Promise<CompanyDetails> => {
    const requestId = ++selectionRequestId.current;
    if (!companies.some((company) => company.id === companyId)) {
      throw new ApiError("This company is not available to your account.", 404);
    }

    setSelectionStatus("loading");
    setSelectionError(null);
    try {
      const details = await getCompanyDetails(companyId);
      if (requestId === selectionRequestId.current) {
        setSelectedCompanyId(details.id);
        setSelectedCompanyDetails(details);
        setSelectionStatus("ready");
        persistSelectedCompanyId(details.id);
      }
      return details;
    } catch (cause) {
      if (requestId === selectionRequestId.current) {
        setSelectionError(cause instanceof Error ? cause.message : "Company details could not be loaded.");
        setSelectionStatus("ready");
      }
      throw cause;
    }
  }, [companies]);

  const clearSelectedCompany = useCallback(() => {
    selectionRequestId.current += 1;
    setSelectedCompanyId(null);
    setSelectedCompanyDetails(null);
    setSelectionError(null);
    setSelectionStatus("ready");
    persistSelectedCompanyId(null);
  }, []);

  useEffect(() => {
    const initialization = ++initializationId.current;
    let active = true;

    void Promise.resolve().then(async () => {
      if (!active) return;
      if (session.status === "unauthenticated") {
        setCompanies([]);
        setStatus("ready");
        setError(null);
        setSelectedCompanyId(null);
        setSelectedCompanyDetails(null);
        setSelectionStatus("ready");
        setSelectionError(null);
        return;
      }
      if (session.status !== "authenticated") return;

      setSelectionStatus("loading");
      try {
        const result = await refreshCompanies();
        if (!active || initialization !== initializationId.current) return;
        const storedId = readSelectedCompanyId();
        if (!storedId || !result.some((company) => company.id === storedId)) {
          setSelectedCompanyId(null);
          setSelectedCompanyDetails(null);
          if (storedId) persistSelectedCompanyId(null);
          setSelectionStatus("ready");
          return;
        }

        try {
          const details = await getCompanyDetails(storedId);
          if (!active || initialization !== initializationId.current) return;
          setSelectedCompanyId(details.id);
          setSelectedCompanyDetails(details);
          setSelectionError(null);
        } catch (cause) {
          if (!active || initialization !== initializationId.current) return;
          if (cause instanceof ApiError && cause.status === 404) {
            persistSelectedCompanyId(null);
            setSelectedCompanyId(null);
            setSelectedCompanyDetails(null);
          } else {
            setSelectionError(cause instanceof Error ? cause.message : "Company details could not be loaded.");
          }
        } finally {
          if (active && initialization === initializationId.current) setSelectionStatus("ready");
        }
      } catch {
        if (active && initialization === initializationId.current) setSelectionStatus("ready");
      }
    });

    return () => { active = false; };
  }, [authenticatedUserId, refreshCompanies, session.status]);

  const selectedCompany = useMemo(
    () => companies.find((company) => company.id === selectedCompanyId) ?? null,
    [companies, selectedCompanyId],
  );
  const value = useMemo<CompanyContextValue>(() => ({
    companies,
    status,
    error,
    refreshCompanies,
    selectedCompanyId,
    selectedCompany,
    selectedCompanyDetails,
    selectionStatus,
    selectionError,
    selectCompany,
    clearSelectedCompany,
  }), [companies, status, error, refreshCompanies, selectedCompanyId, selectedCompany, selectedCompanyDetails, selectionStatus, selectionError, selectCompany, clearSelectedCompany]);

  return <CompanyContext.Provider value={value}>{children}</CompanyContext.Provider>;
}

export function useCompanies(): CompanyContextValue {
  const context = useContext(CompanyContext);
  if (!context) throw new Error("useCompanies must be used within CompanyProvider.");
  return context;
}
