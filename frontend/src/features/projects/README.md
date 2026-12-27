# Projects feature

Project API types mirror `Contracts/Projects/ProjectDtos.cs`. All browser requests use the shared same-origin API client, including its antiforgery flow for create and update requests. Project IDs are only selection hints: the selected company provider supplies the company scope, and the backend checks project access on every request.

`ProjectProvider` keeps a selected project only after a company-scoped `GET` succeeds. It stores the company and project IDs together, clears selection on company changes, and revalidates persisted selection after the active company is restored.

The nested route `/companies/[companyId]/projects/[projectId]` is the project overview. Its dashboard uses these existing company-and-project-scoped GET endpoints:

- `/tasks` returns the project's task response array.
- `/workers?page=1&pageSize=1` and `/workers?page=1&pageSize=1&status=Active` provide total and active counts from `ProjectWorkersPageResponse.TotalCount`.
- `/materials?page=1&pageSize=1` and `/materials?page=1&pageSize=5&lowStock=true` provide inventory counts and low-stock item rows from `ProjectMaterialsPageResponse`.
- `/equipment?page=1&pageSize=1` and `/equipment?page=1&pageSize=5&status=UnderMaintenance` provide equipment counts and maintenance-status rows from `ProjectEquipmentPageResponse`.
- `/financial-reports/overview` provides expense and payment totals by currency from `ProjectFinancialOverviewResponse`.

Counts come from backend list metadata or returned task records. Each dashboard resource has independent loading, error, retry, and empty states.

There is no notification or activity endpoint, so the overview does not show a recent activity feed. The frontend currently has no task, worker, material, equipment, expense, or payment management routes; module navigation is omitted until those screens exist. The equipment API exposes current status and per-asset maintenance history, but no upcoming service schedule or due-date field for a project-wide maintenance calendar.
