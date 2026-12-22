# Construction Site Management System

A lightweight, individual Event-Driven Programming (EDP) course project built with **C# and ASP.NET Core on .NET 10**. The browser interface uses HTML, CSS and JavaScript. Data is stored in a JSON file; no external NuGet packages or database server are required.

## Run the application

From this folder, open a terminal and run:

```bash
dotnet --version
dotnet run
```

Open **http://localhost:5000** in your browser.

The project targets `net10.0`. Make sure the .NET 10 SDK is installed.

## Main features

- Dashboard with resource totals and task completion progress
- Worker registration, editing, deletion and task assignment overview
- Material inventory with stock receiving, consumption, units and low-stock warnings
- Equipment records, availability status, service history and maintenance dates
- Task assignment with descriptions, priorities, deadlines and status
- Search/filter fields, responsive layout, light/dark theme and refresh settings
- Persistent notification history with timestamps
- Summary tables for task completion, material movement and equipment maintenance

## Event-Driven Programming design

`SiteService` is the event publisher and contains the business rules. `SiteEventHandler` is the custom delegate, and `SiteEventArgs` carries notification messages. `Program.cs` subscribes to the events and handles them by recording timestamped notifications.

Events implemented:

- `WorkerAssigned`
- `MaterialReceived`
- `MaterialConsumed`
- `LowStock`
- `TaskStarted`
- `TaskCompleted`
- `MaintenanceDue`
- `EquipmentServiced`
- `DeadlineApproaching`
- `DataChanged` for persistence

A `System.Timers.Timer` raises its `Elapsed` event every 30 seconds. Its handler calls the maintenance and deadline checks, which can raise `MaintenanceDue` and `DeadlineApproaching`.

## Data storage

The application saves data to `site.json` beside the built application. Saving writes to a temporary file first and then replaces the data file. Keep a backup of `site.json` before replacing the application or changing the data model.

If you are upgrading from an older version with a different JSON structure, back up and remove the old `bin/Debug/net10.0/site.json` once before the first run of this version. The application will create a new data file.

## Project scope

This version intentionally keeps JSON storage and does not include login/roles, SQLite, or a full Project entity. These are possible future enhancements, not required for demonstrating the core EDP concepts.


## Professional interface update
The browser interface now uses a consistent sans-serif type system, dark operations sidebar, workspace header, refined metric cards, improved forms and tables, responsive spacing, and clear empty states. Existing API endpoints and EDP event behavior are retained.
# Invitation acceptance production readiness

Invitation acceptance currently performs the membership and invitation state changes in one PostgreSQL transaction. Before production rollout, add a transactional outbox for invitation and membership notifications, an audit subsystem, invitation revocation, company role management, and ownership transfer.
