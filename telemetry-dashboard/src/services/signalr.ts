import * as signalR from "@microsoft/signalr";
import { HUB_URL } from "../config";
import { api } from "./api";

export interface TelemetryPacket {
    timestamp: number;
    sensorId: number;
    value: number;
    flags: number;
}

/** Matches the backend AlertSeverity enum. */
export const Severity = { None: 0, Warning: 1, High: 2, Critical: 3 } as const;

export interface AlertFrame {
    alertId: string;
    timestamp: number;
    sensorId: number;
    value: number;
    zScore: number;
    windowMean: number;
    windowStdDev: number;
    absoluteThreshold: number;
    severity: number; // 1 = Warning, 2 = High, 3 = Critical
    reason: string;
}

export interface MetricsFrame {
    timestamp: number;
    ingestPerSecond: number;
    processedPerSecond: number;
    latencyP50Ms: number;
    latencyP95Ms: number;
    latencyP99Ms: number;
    latencyMaxMs: number;
    channelDepth: number;
    droppedTotal: number;
    connectedClients: number;
    simulationRunning: boolean;
    simulationStopReason: string | null;
    db: string;
    persistedRowsTotal: number;
    persistSampleEvery: number;
}

/**
 * connecting   – first attempt, nothing heard yet
 * waking       – /health is not answering yet (free-tier server is cold-starting)
 * live         – SignalR connected
 * reconnecting – connection lost, retrying
 */
export type ConnectionState = "connecting" | "waking" | "live" | "reconnecting";

type Listener<T> = (value: T) => void;

/** Never give up: quick retries first, then every 10 s. */
const retryPolicy: signalR.IRetryPolicy = {
    nextRetryDelayInMilliseconds: (ctx) => [0, 2000, 5000][ctx.previousRetryCount] ?? 10_000,
};

const WAKING_AFTER_MS = 2500;
const HEALTH_RETRY_MS = 3000;

function sleep(ms: number) {
    return new Promise((resolve) => setTimeout(resolve, ms));
}

class TelemetrySignalRService {
    private connection: signalR.HubConnection | null = null;
    private starting = false;
    private state: ConnectionState = "connecting";

    private packetListeners: Listener<TelemetryPacket>[] = [];
    private alertListeners: Listener<AlertFrame>[] = [];
    private metricsListeners: Listener<MetricsFrame>[] = [];
    private stateListeners: Listener<ConnectionState>[] = [];

    /** Waits for /health (showing "waking" if it is slow), then opens the hub. Safe to call twice. */
    public async connect() {
        if (this.connection || this.starting) return;
        this.starting = true;
        try {
            await this.waitForServer();
            await this.startHub();
        } finally {
            this.starting = false;
        }
    }

    private async waitForServer() {
        while (true) {
            const slow = setTimeout(() => this.setState("waking"), WAKING_AFTER_MS);
            try {
                await api.health(70_000); // a cold start on Render can take about a minute
                clearTimeout(slow);
                return;
            } catch {
                clearTimeout(slow);
                this.setState("waking");
                await sleep(HEALTH_RETRY_MS);
            }
        }
    }

    private async startHub() {
        const connection = new signalR.HubConnectionBuilder()
            .withUrl(HUB_URL, { withCredentials: true })
            .withAutomaticReconnect(retryPolicy)
            .configureLogging(signalR.LogLevel.Warning)
            .build();

        connection.on("ReceiveTelemetry", (packet: TelemetryPacket) => {
            for (const l of this.packetListeners) l(packet);
        });
        connection.on("ReceiveAlert", (alert: AlertFrame) => {
            for (const l of this.alertListeners) l(alert);
        });
        connection.on("ReceiveMetrics", (frame: MetricsFrame) => {
            for (const l of this.metricsListeners) l(frame);
        });

        connection.onreconnecting(() => this.setState("reconnecting"));
        connection.onreconnected(() => this.setState("live"));
        connection.onclose(() => {
            // Automatic reconnect gave up or the server closed us: start over.
            this.connection = null;
            this.setState("reconnecting");
            setTimeout(() => void this.connect(), HEALTH_RETRY_MS);
        });

        this.connection = connection;

        while (true) {
            try {
                await connection.start();
                this.setState("live");
                return;
            } catch {
                this.setState("reconnecting");
                await sleep(5000);
                await this.waitForServer();
            }
        }
    }

    private setState(next: ConnectionState) {
        if (this.state === next) return;
        // Once we were live, a lost connection is "reconnecting", not "connecting".
        this.state = next;
        for (const l of this.stateListeners) l(next);
    }

    public getState(): ConnectionState {
        return this.state;
    }

    public onState(listener: Listener<ConnectionState>) {
        this.stateListeners.push(listener);
        return () => { this.stateListeners = this.stateListeners.filter((l) => l !== listener); };
    }

    public onTelemetry(listener: Listener<TelemetryPacket>) {
        this.packetListeners.push(listener);
        return () => { this.packetListeners = this.packetListeners.filter((l) => l !== listener); };
    }

    public onAlert(listener: Listener<AlertFrame>) {
        this.alertListeners.push(listener);
        return () => { this.alertListeners = this.alertListeners.filter((l) => l !== listener); };
    }

    public onMetrics(listener: Listener<MetricsFrame>) {
        this.metricsListeners.push(listener);
        return () => { this.metricsListeners = this.metricsListeners.filter((l) => l !== listener); };
    }
}

export const signalRService = new TelemetrySignalRService();
