# SiteLedger frontend

The frontend is a Next.js App Router application in the existing modular monolith. ASP.NET Core .NET 10 remains the source of truth for authentication, authorization, validation, and business data. PostgreSQL access stays in the backend.

## Local development

1. Install the repository's documented Node.js 26.15.1 and npm 11.21.3 versions.
2. Start the ASP.NET Core backend on `http://localhost:5000`.
3. From this directory, copy `.env.example` to `.env.local`.
4. Configure the backend confirmation origin as `Email__ConfirmationLink__PublicOrigin=http://localhost:3000` and configure its SMTP settings when testing actual delivery.
5. Install and run the frontend:

   ```sh
   npm ci
   npm run dev
   ```

6. Open `http://localhost:3000`.

`BACKEND_API_URL` is a server-only Next.js rewrite target. Browser code calls relative `/api/v1/...` paths, so the browser talks to the frontend origin and the Next.js server forwards the request to ASP.NET Core. Do not prefix this variable with `NEXT_PUBLIC_`.

The API client sends same-origin credentials. For unsafe methods, it first requests `/api/v1/auth/csrf`, keeps the returned request token in JavaScript memory, and sends it in `X-CSRF-TOKEN`. If the backend explicitly rejects that token, the client refreshes it and retries once. The backend-managed `cmp.csrf` and `cmp.session` cookies remain HttpOnly and are sent by the browser; the frontend never reads or stores either cookie or token in localStorage.

The auth feature uses the existing `/api/v1/auth/register`, `/confirm-email`, `/login`, `/me`, `/logout`, and `/csrf` routes. Confirmation links put `userId` and `token` in the fragment as `#confirm-email?userId=…&token=…`; the confirmation page removes the fragment from history before submitting `{ userId, token }`. The registration response is deliberately generic, so the UI does not claim account creation or email delivery.

## Available commands

- `npm run dev` — local development server
- `npm run lint` — ESLint
- `npm run typecheck` — strict TypeScript check
- `npm run build` — production build
- `npm run start` — serve a production build

## API contract status

The backend currently has no OpenAPI or Swagger registration. The frontend therefore limits executable requests to inspected authentication routes and does not define company or project response schemas. A follow-up backend change can add the .NET 10 `Microsoft.AspNetCore.OpenApi` package and register/map the document only in Development:

```csharp
if (builder.Environment.IsDevelopment())
    builder.Services.AddOpenApi();

// After app.Build()
if (app.Environment.IsDevelopment())
    app.MapOpenApi();
```

The generated document can then be used to generate frontend types from the actual route contracts. No backend changes are included in this foundation.

The dashboard, companies, projects, and project-operations areas are structural foundations. Auth routes and session state call the existing backend; workspace data screens are not implemented yet. Authentication state controls presentation only, and backend authorization remains authoritative.
