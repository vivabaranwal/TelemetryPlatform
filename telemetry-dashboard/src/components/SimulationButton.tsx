/**
 * SimulationButton.tsx
 *
 * Start / Stop control for the in-process simulation.
 *
 * State only changes on: mount (one status GET once live), a click (one POST),
 * and the once-per-second metrics frame (which says whether a run is active, so
 * an auto-stop on the server shows up here). Never on telemetry packets.
 */

import { useEffect, useRef, useState } from 'react';
import { Play, Square, Loader2 } from 'lucide-react';
import { api, ApiError } from '../services/api';
import { signalRService } from '../services/signalr';
import type { ConnectionState } from '../services/signalr';

type SimState = 'stopped' | 'running' | 'loading';

function describeStop(reason: string | null, maxMinutes: number): string | null {
    switch (reason) {
        case 'max-duration': return `Stopped automatically after ${maxMinutes} minutes. Press Start to run again.`;
        case 'no-dashboard': return 'Stopped automatically: no dashboard was open for 2 minutes.';
        default: return null;
    }
}

export function SimulationButton({ connection }: { connection: ConnectionState }) {
    const [simState, setSimState] = useState<SimState>('stopped');
    const [message, setMessage] = useState<string | null>(null);
    const [maxMinutes, setMaxMinutes] = useState(15);
    const live = connection === 'live';
    const simRef = useRef<SimState>(simState);
    useEffect(() => { simRef.current = simState; }, [simState]);

    // Sync with the backend once connected (handles a refresh mid-run).
    useEffect(() => {
        if (!live) return;
        api.simulationStatus()
            .then((s) => {
                setSimState(s.isRunning ? 'running' : 'stopped');
                setMaxMinutes(s.maxMinutes || 15);
            })
            .catch(() => { /* metrics frames will sync us */ });
    }, [live]);

    // Follow server-side auto-stops via the metrics frame.
    useEffect(() => signalRService.onMetrics((frame) => {
        const prev = simRef.current;
        if (prev === 'loading') return;
        const next: SimState = frame.simulationRunning ? 'running' : 'stopped';
        if (prev === next) return;
        if (prev === 'running') {
            const why = describeStop(frame.simulationStopReason, maxMinutes);
            if (why) setMessage(why);
        }
        setSimState(next);
    }), [maxMinutes]);

    const handleClick = async () => {
        if (simState === 'loading' || !live) return;
        const starting = simState === 'stopped';
        setSimState('loading');
        setMessage(null);

        try {
            const s = starting ? await api.startSimulation() : await api.stopSimulation();
            setSimState(s.isRunning ? 'running' : 'stopped');
            if (s.maxMinutes) setMaxMinutes(s.maxMinutes);
        } catch (err) {
            if (err instanceof ApiError && err.status === 409) {
                // Already in that state (e.g. another viewer pressed it): re-sync.
                const s = await api.simulationStatus().catch(() => null);
                setSimState(s?.isRunning ? 'running' : 'stopped');
                return;
            }
            setSimState(starting ? 'stopped' : 'running');
            setMessage(err instanceof ApiError ? err.message : 'Something went wrong. Please try again.');
        }
    };

    const config = {
        stopped: { label: 'Start simulation', icon: <Play size={16} />, className: 'bg-green-600 hover:bg-green-500 border-green-500 shadow-green-900/50' },
        running: { label: 'Stop simulation', icon: <Square size={16} />, className: 'bg-red-600 hover:bg-red-500 border-red-500 shadow-red-900/50' },
        loading: { label: 'Please wait…', icon: <Loader2 size={16} className="animate-spin" />, className: 'bg-slate-700 border-slate-600' },
    } as const;

    const { label, icon, className } = config[simState];
    const disabled = simState === 'loading' || !live;

    return (
        <div className="flex flex-col items-start gap-1">
            <button
                onClick={() => void handleClick()}
                disabled={disabled}
                aria-label={label}
                title={live ? label : 'Waiting for the server…'}
                className={`flex items-center gap-2 px-5 py-2.5 rounded-lg border text-sm font-mono font-bold text-white shadow-lg transition-colors select-none disabled:opacity-60 disabled:cursor-not-allowed ${className}`}
            >
                {icon}
                <span>{label}</span>
            </button>
            {message && (
                <p role="alert" className="text-xs font-mono text-amber-300 max-w-xs">{message}</p>
            )}
            {simState === 'running' && !message && (
                <p className="text-[11px] font-mono text-slate-500">Stops by itself after {maxMinutes} min.</p>
            )}
        </div>
    );
}
