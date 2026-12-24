/**
 * Public API base URL, baked in at build time from VITE_API_URL
 * (set it in Vercel > Project > Settings > Environment Variables).
 * Not a secret: it is visible to every visitor. Never put keys in VITE_ variables.
 */
const raw = (import.meta.env.VITE_API_URL as string | undefined)?.trim();

export const API_URL = (raw && raw.length > 0 ? raw : 'http://localhost:8080').replace(/\/+$/, '');

export const HUB_URL = `${API_URL}/hubs/telemetry`;
