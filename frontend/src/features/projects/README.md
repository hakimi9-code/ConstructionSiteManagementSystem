# Projects feature

Project API types mirror `Contracts/Projects/ProjectDtos.cs`. All browser requests use the shared same-origin API client, including its antiforgery flow for create and update requests. Project IDs are only selection hints: the selected company provider supplies the company scope, and the backend checks project access on every request.

`ProjectProvider` keeps a selected project only after a company-scoped `GET` succeeds. It stores the company and project IDs together, clears selection on company changes, and revalidates persisted selection after the active company is restored.
