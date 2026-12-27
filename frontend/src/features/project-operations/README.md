# Project operations feature

The task management screen is available at `/companies/[companyId]/projects/[projectId]/tasks`. It uses the authenticated company-and-project-scoped task API and the project worker list API. Remaining task/worker/material/equipment/expense screens have not been implemented; keep future integrations scoped to these same company and project routes.

Task transitions supported by the backend are `Pending` to `InProgress` through `POST /tasks/{taskId}/start`, then `InProgress` to `Completed` through `POST /tasks/{taskId}/complete`. There is no task delete endpoint.

Task assignment takes `AssigneeCompanyMembershipId`. The project worker list returns project worker IDs and no membership mapping; the company member list contract also omits membership IDs. The task screen therefore displays the project worker roster but does not offer invalid assignment choices. Existing assignments are retained while editing and can be cleared with confirmation.
