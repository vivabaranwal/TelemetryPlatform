# TelemetryPlatform

**Live demo:** LIVE_URL &nbsp;·&nbsp; Deploy it yourself: [DEPLOY.md](DEPLOY.md)

Real-time telemetry pipeline and dashboard for simulated aerospace components (hydraulic pumps,
fuel flow regulators, landing gear actuators). A .NET 8 backend ingests sensor readings through a
bounded in-memory channel, runs anomaly detection on every reading, stores a sample in PostgreSQL
and streams data, alerts and pipeline metrics to a React dashboard over SignalR.

---

## Features (what the code does)

- **In-process simulation**: 10 sensors × 100 Hz = 1,000 packets/s (sine wave + Gaussian noise, random spikes), started and stopped from the dashboard. A run stops by itself after 15 minutes, or after 2 minutes with no dashboard connected.
- **Bounded channel** (`System.Threading.Channels`, 8,192 items, DropOldest) between producers and a single processing worker; drops are counted.
- **Anomaly detection on every point**: rolling mean and standard deviation (Welford's method over a 100-sample window per sensor, O(window) per point, no allocations) combined with an absolute limit. Severities: Warning (z ≥ 2), High (z ≥ 3 or value above the limit), Critical (both).
- **Live streaming over SignalR**: 1 in 10 points per sensor to the charts, every alert, and a metrics frame once per second.
- **Pipeline metrics HUD**: ingest rate, enqueue-to-broadcast latency p50/p95/p99, queue depth, dropped count, viewers, stored rows.
- **PostgreSQL persistence** with Npgsql binary COPY in batches, sampled (1 in 10 points per sensor by default) and with a 6-hour retention job, so a free 0.5 GB database stays small. Optional: without a database the app runs with persistence off.
- **Dashboard**: uPlot canvas charts updated outside React's render cycle, threshold line and critical zone, connection state pill (connecting / waking server / live / reconnecting), free-tier wake-up banner, anomaly feed, per-sensor warning drawer with duration and severity filters and Excel (.xlsx) export.
- **Hardening for a public URL**: CORS limited to the dashboard and its Vercel previews, per-IP rate limits, request size limits, security headers, no stack traces in production, Swagger off in production. See [DEPLOY.md § Security](DEPLOY.md#8-security).
- **Tests**: 88 xUnit tests (domain layout, ring buffer and detection, persistence batching/sampling/retention, auto-stop, SignalR broadcasting, connection-string parsing, API security rules) and a GitHub Actions workflow.

## Measured performance

`tools/LoadTest` pushes packets at a fixed rate through the same channel → worker → anomaly detection →
SignalR broadcast path the API uses (shared DI setup; no database, no connected clients) and measures
the time from channel enqueue to broadcast dispatch for every point.

Measured on **a 4-core cloud Linux VM** (Intel Xeon @ 2.10 GHz, 16 GB RAM, Ubuntu 24.04, .NET 8.0.34, Release build), 2026-12-23:

| Target rate | Duration | Achieved ingest | Dropped | p50 | p95 | p99 | max |
|---|---|---|---|---|---|---|---|
| 1,000 packets/s | 30 s | 1,000 packets/s | 0 | 0.124 ms | 0.195 ms | 0.261 ms | 7.70 ms |
| 10,000 packets/s | 20 s | 10,000 packets/s | 0 | 0.118 ms | 0.186 ms | 0.241 ms | 6.37 ms |
| 50,000 packets/s | 20 s | 50,015 packets/s | 0 | 0.115 ms | 0.197 ms | 0.260 ms | 4.13 ms |

Raw output: [docs/benchmarks/loadtest-2026-12-23.txt](docs/benchmarks/loadtest-2026-12-23.txt). What these numbers do **not**
include: network transfer to browsers, many connected clients, or database writes (persistence runs on its
own background writer and is off in the load test). On a Render free instance (0.1 CPU) the live numbers
will be higher; the HUD shows the real values of the deployed server.

Reproduce:

```bash
cd TelemetryPlatform
dotnet run -c Release --project tools/LoadTest -- --rate 1000 --seconds 30
```

---

## Architecture

```
 Vercel                                Render (Docker, .NET 8)                         Neon
+-------------------+  HTTPS + WSS   +--------------------------------------------+   +-------------+
| React 19 + Vite   | <------------> | ASP.NET Core API + SignalR /hubs/telemetry |   | PostgreSQL  |
| uPlot charts      |                |                                            |   | sensor_     |
| metrics HUD       |                |  SimulationService (10 sensors x 100 Hz)   |   | readings    |
| alert feed        |                |        |                                   |   +-------------+
| Excel export      |                |        v                                   |          ^
+-------------------+                |  Channel<TelemetryPoint> (8192, DropOldest)|          |
                                     |        v                                   |          |
                                     |  TelemetryProcessingWorker                 |          |
                                     |   - anomaly detection (every point)        |          |
                                     |   - broadcast 1 in 10 + alerts ------------+--> dashboards
                                     |   - persist 1 in 10 --> BulkCopyWriter ----+--(COPY)--+
                                     |  MetricsBroadcaster (1/s)                  |
                                     |  RetentionCleanupService (every 10 min)    |
                                     +--------------------------------------------+
```

Endpoints:
- `GET /health`: status, `db` (`ok`, `connecting`, `error` or `not configured`), simulation state, counters. Never queries the database.
- `GET /api/simulation/status`, `POST /api/simulation/start`, `POST /api/simulation/stop` (409 if already in that state, 429 when rate limited).
- SignalR hub `/hubs/telemetry`: server → client `ReceiveTelemetry`, `ReceiveAlert`, `ReceiveMetrics`. Client → server `SendTelemetry` only when `Ingestion__AllowHubIngest=true` (off by default).

## Project structure

```
TelemetryPlatform/                       .NET 8 solution
  src/
    TelemetryPlatform.Domain/            TelemetryPoint (20-byte packed struct), interfaces
    TelemetryPlatform.Application/       anomaly detection, ring buffer, DTOs, latency metrics
    TelemetryPlatform.Infrastructure/    channel, worker, SignalR hub, simulation, persistence, retention
    TelemetryPlatform.Api/               composition root, controllers, CORS / rate limits / security
  tools/
    LoadTest/                            throughput and latency measurement
    SensorSimulator/                     external WebSocket simulator (needs Ingestion__AllowHubIngest=true)
  tests/                                 Domain, Application, Infrastructure and Api test projects
  Dockerfile
telemetry-dashboard/                     React 19 + TypeScript + Vite + Tailwind + uPlot
docs/mockups/                            early HTML mockups
docs/benchmarks/                         load test output
render.yaml                              Render Blueprint (optional)
DEPLOY.md                                free-tier deployment guide
```

## Run locally

Prerequisites: .NET 8 SDK, Node.js 20+ (22 recommended). PostgreSQL is optional.

```bash
# API on http://localhost:8080
cd TelemetryPlatform
dotnet run --project src/TelemetryPlatform.Api

# Dashboard on http://localhost:5173 (talks to http://localhost:8080 by default)
cd telemetry-dashboard
npm ci
npm run dev
```

Open the dashboard and press **Start simulation**. Without a database the API logs a warning and
`/health` shows `"db": "not configured"`; charts, alerts and the HUD still work. To store data locally,
set a connection string as a user secret (Development only) or an env var:

```bash
dotnet user-secrets --project src/TelemetryPlatform.Api set "ConnectionStrings:TelemetryDb" "Host=localhost;Database=telemetry;Username=postgres;Password=<your local password>"
```

All settings and their defaults are listed in [.env.example](.env.example) and [DEPLOY.md](DEPLOY.md#3-environment-variables).

## Tests

```bash
cd TelemetryPlatform && dotnet test TelemetryPlatform.sln
cd telemetry-dashboard && npm run lint && npm run build
```

## Sensor profiles and thresholds (dashboard)

| Sensor ID | Name | Unit | Normal range | Chart threshold |
|---|---|---|---|---|
| 0 | Hydraulic Pump A | psi | 1,500 - 2,500 | 3,500 |
| 1 | Fuel Regulator 1 | g/s | 1,200 - 1,800 | 1,800 |
| 2 | Landing Gear Actuator | mm | 1,400 - 2,200 | 3,200 |
| 3 | Hydraulic Pump B | psi | 1,500 - 2,500 | 3,500 |
| 4 | Fuel Regulator 2 | g/s | 1,200 - 1,800 | 1,800 |
| 5 | Aileron Actuator L | mm | 1,400 - 2,200 | 3,000 |

The simulation runs 10 sensors; the dashboard charts the first six. The backend's absolute alert
limit is one value for all sensors (`AnomalyDetection__AbsoluteThreshold`, default 3,500); the
per-chart lines are visual guides.

## Tech stack

| Layer | Technology |
|---|---|
| Backend | .NET 8, ASP.NET Core, SignalR, System.Threading.Channels |
| Database | PostgreSQL (Neon in production) via Npgsql binary COPY |
| Frontend | React 19, TypeScript, Vite, Tailwind CSS, uPlot, write-excel-file, Lucide |
| Hosting | Render (API, Docker), Vercel (dashboard), Neon (database) |
| CI | GitHub Actions |

## License

MIT.
