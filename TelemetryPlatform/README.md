# TelemetryPlatform

Backend .NET 8 solution for ultra-high-throughput aerospace IoT telemetry pipeline and real-time anomaly detection.

---

## Solution Structure

```
TelemetryPlatform/
├── src/
│   ├── TelemetryPlatform.Domain/          -- TelemetryPoint struct, domain interfaces
│   ├── TelemetryPlatform.Application/     -- Anomaly detection, ring buffer, DTOs
│   ├── TelemetryPlatform.Infrastructure/  -- Channel singleton, SignalR hub, BulkCopyWriter, SimulationService
│   └── TelemetryPlatform.Api/             -- Composition root, controllers, health endpoint
├── tools/SensorSimulator/                 -- Standalone packet generator CLI
└── tests/                                 -- Unit and integration test suites
```

Dependency rule enforced by project references:
```
Api -> Infrastructure -> Application -> Domain
```
Domain has zero outward references. Application never references Infrastructure.

---

## Running the Backend API

```bash
dotnet restore TelemetryPlatform.sln
dotnet build TelemetryPlatform.sln
dotnet run --project src/TelemetryPlatform.Api
```

- API Base URL: `http://localhost:8080` (or `$PORT` if set)
- SignalR Hub: `ws://localhost:8080/hubs/telemetry`
- Swagger Docs: `http://localhost:8080/swagger` (Development only, or `Api__EnableSwagger=true`)

No database is needed to run it: without `ConnectionStrings__TelemetryDb` / `DATABASE_URL`
the API starts with persistence off and `/health` shows `"db": "not configured"`.
For a local database, store the connection string as a user secret (Development only):

```bash
dotnet user-secrets --project src/TelemetryPlatform.Api set "ConnectionStrings:TelemetryDb" "Host=localhost;Database=telemetry;Username=postgres;Password=<your local password>"
```

## Load test

```bash
dotnet run -c Release --project tools/LoadTest -- --rate 1000 --seconds 30
```

Pushes packets through the same channel → worker → anomaly detection → SignalR broadcast
path as the API and prints ingest rate, latency percentiles, queue depth and drops.
See the root README for measured numbers.

---

## Running Tests

```bash
dotnet test TelemetryPlatform.sln --verbosity normal
```
