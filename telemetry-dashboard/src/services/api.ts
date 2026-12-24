import { API_URL } from '../config';

export interface SimulationStatus {
    isRunning: boolean;
    startedAt: string | null;
    packetsSent: number;
    sensorsActive: number;
    stopReason: string | null;
    maxMinutes: number;
}

export interface HealthResponse {
    status: string;
    db: string;
    message?: string | null;
    simulationRunning: boolean;
}

/** Error with a message that is safe and friendly to show in the UI. */
export class ApiError extends Error {
    readonly status: number;
    constructor(status: number, message: string) {
        super(message);
        this.status = status;
    }
}

async function readProblem(res: Response): Promise<string | null> {
    try {
        const body = await res.json();
        return typeof body?.detail === 'string' ? body.detail
            : typeof body?.title === 'string' ? body.title
            : null;
    } catch {
        return null;
    }
}

async function request<T>(path: string, init?: RequestInit, timeoutMs = 15_000): Promise<T> {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), timeoutMs);
    try {
        const res = await fetch(`${API_URL}${path}`, { ...init, signal: controller.signal });
        if (res.ok) return (await res.json()) as T;

        if (res.status === 429) {
            throw new ApiError(429, (await readProblem(res)) ?? 'Too many requests. Please wait a minute and try again.');
        }
        throw new ApiError(res.status, (await readProblem(res)) ?? `The server answered ${res.status}.`);
    } catch (err) {
        if (err instanceof ApiError) throw err;
        throw new ApiError(0, 'Could not reach the server.');
    } finally {
        clearTimeout(timer);
    }
}

export const api = {
    health: (timeoutMs?: number) => request<HealthResponse>('/health', undefined, timeoutMs),
    simulationStatus: () => request<SimulationStatus>('/api/simulation/status'),
    startSimulation: () => request<SimulationStatus>('/api/simulation/start', { method: 'POST' }),
    stopSimulation: () => request<SimulationStatus>('/api/simulation/stop', { method: 'POST' }),
};
