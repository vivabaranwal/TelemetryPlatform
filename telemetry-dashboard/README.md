# telemetry-dashboard

React 19 + TypeScript + Vite dashboard for TelemetryPlatform: live uPlot charts, anomaly feed,
warning history with Excel export, connection state and a pipeline metrics HUD.

```bash
npm ci
npm run dev      # http://localhost:5173, talks to http://localhost:8080
npm run lint
npm run build    # output in dist/
```

`VITE_API_URL` sets the API base URL at build time (see `.env.example`). On Vercel set it under
Project > Settings > Environment Variables. Deployment steps: [../DEPLOY.md](../DEPLOY.md).
