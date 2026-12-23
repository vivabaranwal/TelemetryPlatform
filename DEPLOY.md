# Deploying TelemetryPlatform (free tier)

Everything below uses free plans that need no card: **Neon** (PostgreSQL), **Render** (API)
and **Vercel** (dashboard). Do the steps in order; the whole thing takes about 20 minutes.

> **Rotate this key:** an early commit (`cf48cff`, file `TelemetryPlatform/CreateDbApp/Program.cs`)
> contained a hard-coded password for a local PostgreSQL `postgres` user. The file is deleted on
> this branch, but the value stays in git history. If that password is used anywhere else
> (another database, an account), change it there. It is not used by this deployment.

## 1. Architecture

1. **Dashboard** (React 19 + Vite, static) on **Vercel**; it talks to the API over HTTPS and a SignalR WebSocket.
2. **API** (.NET 8, Docker) on a **Render** free web service: REST (`/health`, `/api/simulation/*`) and the SignalR hub `/hubs/telemetry`.
3. Inside the API: simulation (10 sensors × 100 Hz) → bounded channel → worker (z-score + absolute-limit anomaly detection on every point) → SignalR broadcast (1 in 10 points, all alerts, a metrics frame per second).
4. One point in 10 per sensor is written to **Neon** PostgreSQL with binary COPY; rows older than 6 h are deleted every 10 min.
5. Without a database the API still runs (persistence off, `"db": "not configured"` on `/health`); runs stop by themselves after 15 min, or 2 min with no dashboard open.

## 2. Accounts to create

| Service | Plan | What for | Sign up |
|---|---|---|---|
| GitHub | (you have it) | source repo | |
| Neon | Free | PostgreSQL database | neon.tech, sign in with GitHub or email |
| Render | Free (Hobby workspace) | the API container | render.com, sign in with GitHub or email |
| Vercel | Hobby | the dashboard | vercel.com, sign in with GitHub |

No API keys or other paid services are used.

## 3. Environment variables

### Render (API)

| Variable | Required | Value / where it comes from |
|---|---|---|
| `ConnectionStrings__TelemetryDb` | for storage | Neon: Project > **Connect** > copy the connection string (turn **Connection pooling off** to get the direct host). The `postgresql://…` URL works as is; it is converted to Npgsql form with `SSL Mode=Require`. Leave unset to run without a database. |
| `AllowedOrigins__Frontend` | yes | Your production dashboard URL from Vercel, e.g. `https://telemetry-dashboard.vercel.app` (no trailing slash; several allowed, comma separated). |
| `ASPNETCORE_ENVIRONMENT` | yes | `Production` (already set in the Dockerfile; set it anyway). |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | yes | `true`, so rate limits see the visitor's IP behind Render's proxy. |
| `Cors__VercelProjectName` | for previews | Your Vercel project name (Vercel > Project > Settings > General), default `telemetry-dashboard`. |
| `Cors__VercelTeamSlug` | for previews | Your Vercel scope slug, the last part of preview URLs, default `vivabaranwals-projects`. Previews like `https://telemetry-dashboard-abc123xyz-vivabaranwals-projects.vercel.app` are then allowed. |
| `DATABASE_URL` | no | Alternative to `ConnectionStrings__TelemetryDb` (used only if that one is empty). |

Optional tuning (defaults in brackets): `Persistence__SampleEvery` [10], `Persistence__RetentionHours` [6],
`Simulation__MaxMinutes` [15], `Simulation__IdleStopMinutes` [2], `Simulation__SensorCount` [10],
`Simulation__Hz` [100], `RateLimiting__SimulationPermitsPerMinute` [10], `RateLimiting__GlobalPermitsPerMinute` [300],
`Server__MaxRequestBodyBytes` [16384], `Api__EnableSwagger` [false in Production], `Ingestion__AllowHubIngest` [false].
`PORT` is set by Render automatically; do not set it.

### Vercel (dashboard)

| Variable | Required | Value / where it comes from |
|---|---|---|
| `VITE_API_URL` | yes | The Render service URL from the Render dashboard, e.g. `https://telemetry-api.onrender.com` (no trailing slash). It is public (built into the JavaScript), not a secret. |

Templates: [`.env.example`](.env.example) and [`telemetry-dashboard/.env.example`](telemetry-dashboard/.env.example).

## 4. Deploy, click by click

### 4.1 Neon (database)

1. neon.tech > **Sign up** > create a project: name `telemetry`, Postgres version default, region close to your Render region (e.g. AWS US East (Ohio) with Render Ohio, or Frankfurt with Frankfurt).
2. On the project dashboard click **Connect**. Database `neondb`, role `neondb_owner`; switch **Connection pooling** off; copy the connection string (`postgresql://…?sslmode=require`).
3. Nothing else: the API creates the `sensor_readings` table and indexes on first start.

### 4.2 Render (API)

1. render.com > **New +** > **Web Service**.
2. Choose **Public Git Repository**, paste `https://github.com/vivabaranwal/TelemetryPlatform`, click **Connect**.
   (Or connect your GitHub account and pick the repo; see the note on auto-deploy below.)
3. Fill in:
   - **Name**: `telemetry-api` (this becomes `https://telemetry-api.onrender.com`, or with a suffix if taken)
   - **Region**: same area as the Neon database
   - **Branch**: `main` (after this PR is merged; use `deploy-ready` to try it before merging)
   - **Root Directory**: `TelemetryPlatform`
   - **Language / Runtime**: `Docker` (Render detects the Dockerfile; **Dockerfile Path** `./Dockerfile`, **Docker Build Context** `.`, both relative to the root directory)
   - **Instance Type**: **Free**
4. **Environment Variables** > add `ConnectionStrings__TelemetryDb` (Neon string from 4.1), `ASPNETCORE_ENVIRONMENT=Production`,
   `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, `Cors__VercelProjectName`, `Cors__VercelTeamSlug`.
   Leave `AllowedOrigins__Frontend` for step 4.4 (or set it now if you already know the Vercel URL).
5. **Advanced** > **Health Check Path**: `/health`.
6. **Deploy Web Service**. The first Docker build takes a few minutes. When it is live, open
   `https://<your-service>.onrender.com/health` and check `"db": "ok"` (or `"connecting"` until the first write).
7. Copy the service URL for Vercel.

**Auto-deploy:** a service created from a *public repository URL* does **not** redeploy on push.
After every merge, redeploy by hand: service page > **Manual Deploy** > **Deploy latest commit**.
If you connect your GitHub account to Render and create the service from the connected repo instead,
pushes to the branch deploy automatically. With GitHub connected you can also use
**New +** > **Blueprint** with the [`render.yaml`](render.yaml) in this repo, which sets the same options
and asks for the two secret values.

### 4.3 Vercel (dashboard)

If the project already exists in Vercel, skip to step 3.

1. vercel.com > **Add New…** > **Project** > import `vivabaranwal/TelemetryPlatform`.
2. **Root Directory**: `telemetry-dashboard` (Framework Preset: Vite; build `npm run build`, output `dist` are picked up from `vercel.json`).
3. **Settings** > **Environment Variables**: add `VITE_API_URL` = the Render URL from 4.2, for **Production** and **Preview**.
4. **Deploy** (or **Deployments** > latest > **Redeploy** if the project existed, so the new variable is built in).
5. Note the production domain (Project > **Domains**, e.g. `https://telemetry-dashboard.vercel.app`), the project name and
   the scope slug at the end of preview URLs.

### 4.4 Connect the two

1. Render > your service > **Environment** > set `AllowedOrigins__Frontend` to the Vercel production URL. If the Vercel project
   name or scope differ from the defaults, update `Cors__VercelProjectName` / `Cors__VercelTeamSlug` too.
2. **Save Changes** (Render redeploys with the new variables; if it does not, **Manual Deploy** > **Deploy latest commit**).
3. Put the dashboard URL in the `LIVE_URL` placeholder at the top of `README.md`.

## 5. Check that it works

URLs:
- API health: `https://<your-service>.onrender.com/health` → `"status": "Healthy"`, `"db": "ok"`
- Simulation status: `https://<your-service>.onrender.com/api/simulation/status`
- Dashboard: `https://<your-project>.vercel.app`

Smoke test (3 steps):
1. Open the dashboard. The pill shows **WAKING SERVER** with the "Waking up the server…" banner if Render was asleep, then **LIVE** (up to a minute).
2. Press **Start simulation**. Within a few seconds the six charts move, alerts appear in the Anomaly Feed, and the metrics HUD shows about 1,000 ingest/s with p50/p95/p99 latency, queue 0 and a growing DB row count.
3. Click the amber triangle on a chart, then **Export Excel**: an `.xlsx` with *Warnings* and *Summary* sheets downloads.

Optional: Neon > **SQL Editor** > `select count(*), max(to_timestamp(timestamp_ms/1000.0)) from sensor_readings;`
(about 100 rows per second while a run is active).

## 6. Decisions

- **Render web service from the existing Dockerfile**, not a native .NET runtime: Render has no native .NET build. The Dockerfile now restores in a cached layer, runs as the image's non-root user and uses workstation GC to stay inside 512 MB. `railway.json` is removed.
- **Docker image not built here**: the machine used for this work has no Docker daemon. The image's commands were reproduced instead (`dotnet publish -c Release`, then `dotnet TelemetryPlatform.Api.dll` with `ASPNETCORE_ENVIRONMENT=Production`, `DOTNET_RUNNING_IN_CONTAINER=true`, `PORT`), with no database and with a fake `DATABASE_URL`; `/health` answered both times and the process did not crash. The first real image build happens on Render.
- **Persistence sampling is counted per sensor** (one point in N of each sensor), not globally: the ten sensors arrive interleaved, and a global 1-in-10 counter would have stored almost only one sensor. The dashboard broadcast (also 1 in 10) uses the same per-sensor rule instead of the old random pick, so every chart gets an even share.
- **External ingestion over the hub is off** (`Ingestion__AllowHubIngest=false`). On a public URL any visitor could otherwise push fake data. `tools/SensorSimulator` needs it set to `true` locally.
- **Hub broadcast methods removed**: `TelemetryHub` had public `BroadcastAlertAsync`/`BroadcastTelemetryAsync` methods that any SignalR client could invoke to fake alerts on everyone's screen. Broadcasting now happens only server-side through `IHubContext`.
- **Vercel preview CORS pattern** is `https://{project}-{7–12 letters/digits}-{scope}.vercel.app`, configurable by `Cors__VercelProjectName` and `Cors__VercelTeamSlug`. Branch aliases (`{project}-git-{branch}-{scope}.vercel.app`) are not matched: that shape can be imitated by another Vercel account's project name. Add one to `AllowedOrigins__Frontend` if you need it.
- **Localhost origins are allowed only in Development.** To use a local dashboard against the Render API, add `http://localhost:5173` to `AllowedOrigins__Frontend` temporarily.
- **Default port 8080** when `PORT` is not set (was 5000 with `dotnet run`); the dashboard's local default changed to match.
- **`/health` never queries the database**, so Render's health checks do not keep Neon's compute awake. It reports the last known state from the writer.
- **Retention runs once at start-up and then every 10 minutes**, only while the API is awake (Render sleeps it after 15 idle minutes).
- **Excel export moved from `xlsx` (SheetJS) to `write-excel-file`**: SheetJS 0.18.5 on npm has two unfixed high-severity advisories and newer SheetJS builds are not on the npm registry. Same two sheets and columns.
- **TelemetryPoint is documented as 20 bytes** (packed `long + double + short + short`); the old docs and test said 16 bytes, which is not possible with these fields, and the test was failing.
- **Alert fields fixed**: the dashboard read `message` and treated severity 2 as critical; the API sends `reason` and severities 1 (Warning), 2 (High), 3 (Critical). Critical alerts were missing from the warning drawer and its export.
- **CreateDbApp deleted**: it held a hard-coded password and is not needed (the API creates its schema).
- **Anomalies are no longer logged at Warning** (about 50 per second at 1,000 pps flooded the console and cost CPU on a 0.1 CPU instance); they are on the dashboard instead.

## 7. Free-tier limits

- **Render free web service**: spins down after 15 minutes without inbound traffic; the next visit waits for a cold start (about a minute; the dashboard shows the waking banner). 512 MB RAM and a small CPU share (0.1 CPU), so the live numbers on Render will be worse than the local load-test numbers; the HUD shows the real ones. 750 free instance hours per workspace per month. No auto-deploy for public-URL services (see 4.2). In-memory state (rate-limit counters, alert history in the browser excepted) resets on every restart.
- **Neon free**: 0.5 GB storage per project; compute auto-suspends after 5 minutes idle (first query after that takes a moment); a monthly compute-hours allowance (see Neon's pricing page for the current number).
- **Database growth (estimate)**: ~100 rows/s while a run is active, roughly 130–150 bytes per row including indexes, so about 50 MB per hour of running simulation (a 15-minute run is about 13 MB). Retention keeps at most 6 hours, so even back-to-back runs for 6 hours stay around 300–350 MB. If you need more headroom, raise `Persistence__SampleEvery` or lower `Persistence__RetentionHours`. Deleted rows are reused by PostgreSQL's autovacuum; the table size plateaus rather than shrinking.
- **Vercel Hobby**: personal, non-commercial use; 100 GB bandwidth per month is far more than this static site needs.
- **Simulation**: one shared run for all visitors; it stops after 15 minutes, or after 2 minutes with no dashboard open.

## 8. Security

What is protected, and how:
- **Secrets**: none in the code or the frontend bundle. The API reads the database string from env vars; the only frontend variable (`VITE_API_URL`) is public. `.env*` files are ignored by git (templates end in `.example`).
- **CORS**: only `AllowedOrigins__Frontend` and this project's Vercel previews, with credentials, never `*`. Tested: unknown origins get no CORS headers.
- **Rate limits** per client IP: 10 simulation start/stop calls per minute, 300 requests per minute overall, friendly JSON 429 with `Retry-After` (shown in the UI). `/health` is exempt so health checks never fail.
- **Request size**: 16 KB body limit in Kestrel and in a server-wide middleware (413 before any endpoint runs); 4 KB SignalR message limit; at most 200 WebSocket connections.
- **Input validation**: the REST endpoints take no input; hub ingestion (off by default) validates sensor id range, finite values, label length, and is limited to 2,000 packets/s per connection.
- **Errors**: Production returns RFC 7807 ProblemDetails with no exception text, stack trace or paths (tested). SignalR detailed errors and Swagger are Development-only (`Api__EnableSwagger=true` turns Swagger on).
- **Headers**: API sends `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, a `default-src 'none'; frame-ancestors 'none'` CSP and HSTS; Vercel serves the dashboard with a CSP (`script-src 'self'`, `connect-src` limited to `*.onrender.com`), nosniff, `X-Frame-Options: DENY` and HSTS. Both hosts are HTTPS-only.
- **SQL**: schema and retention statements are fixed SQL; the cutoff is a typed parameter; inserts use binary COPY. No SQL is built from input.
- **Output**: alert text is generated by the server and rendered as React text (no `dangerouslySetInnerHTML`).
- **Dependencies**: `dotnet list package --vulnerable` reports nothing; `npm audit --omit=dev` reports 0 vulnerabilities (after replacing `xlsx` and updating `ws`). CI runs both.
- **Not applicable here**: there is no LLM, email, file upload, login or cookie in this app, so prompt injection, upload validation and cookie flags have nothing to protect.

What is knowingly not protected:
- **No authentication.** Anyone with the URL can start or stop the one shared simulation (rate limited, and every run stops by itself).
- **The live stream is public.** A non-browser client can connect to the hub without CORS and watch the simulated data. It is demo data with nothing private in it.
- **IP-based limits are approximate**: they trust Render's `X-Forwarded-For`, reset on restart, and many visitors behind one NAT share a limit. A determined attacker can still overload a free instance.
- **The old local password** remains in git history (see the note at the top); history was not rewritten.
