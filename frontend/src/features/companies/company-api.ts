import { apiRequest } from "@/lib/api/client";

export type CompanySummary = {
  id: string;
  name: string;
  slug: string;
  contactEmail: string;
  phoneNumber: string | null;
  address: string | null;
  defaultTimeZone: string;
  membershipRoleCodes: string[];
  membershipJoinedAtUtc: string;
};

export type CompanyDetails = {
  id: string;
  name: string;
  slug: string;
  contactEmail: string;
  phoneNumber: string | null;
  address: string | null;
  defaultTimeZone: string;
  createdAtUtc: string;
  currentUserMembershipRoleCodes: string[];
  concurrencyToken: number;
};

export type CompanyCreationRequest = {
  name: string;
  contactEmail: string;
  address: string | null;
  phoneNumber: string | null;
};

export type CompanyResponse = Omit<CompanyDetails, "createdAtUtc" | "currentUserMembershipRoleCodes" | "concurrencyToken">;

export function listCompanies(): Promise<CompanySummary[]> {
  return apiRequest<CompanySummary[]>("/companies");
}

export function getCompanyDetails(companyId: string): Promise<CompanyDetails> {
  return apiRequest<CompanyDetails>(`/companies/${encodeURIComponent(companyId)}`);
}

export function createCompany(request: CompanyCreationRequest, idempotencyKey: string): Promise<CompanyResponse> {
  return apiRequest<CompanyResponse>("/companies", {
    method: "POST",
    headers: { "Idempotency-Key": idempotencyKey },
    body: request,
  });
}
