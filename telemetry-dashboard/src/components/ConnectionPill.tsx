import { Radio } from 'lucide-react';
import type { ConnectionState } from '../services/signalr';

const STYLES: Record<ConnectionState, { label: string; className: string; pulse: boolean }> = {
    connecting:   { label: 'CONNECTING',     className: 'bg-slate-800 text-slate-300 border-slate-700', pulse: true },
    waking:       { label: 'WAKING SERVER',  className: 'bg-amber-950/60 text-amber-300 border-amber-800', pulse: true },
    live:         { label: 'LIVE',           className: 'bg-cyan-950/60 text-cyan-300 border-cyan-800', pulse: true },
    reconnecting: { label: 'RECONNECTING',   className: 'bg-red-950/60 text-red-300 border-red-800', pulse: true },
};

export function ConnectionPill({ state }: { state: ConnectionState }) {
    const s = STYLES[state];
    return (
        <div
            role="status"
            aria-live="polite"
            className={`flex items-center gap-1.5 px-2.5 py-1 rounded-full border text-xs font-mono ${s.className}`}
        >
            <Radio size={13} className={s.pulse ? 'animate-pulse' : ''} />
            {s.label}
        </div>
    );
}
