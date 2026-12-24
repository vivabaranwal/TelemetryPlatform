import { Loader2 } from 'lucide-react';
import type { ConnectionState } from '../services/signalr';

export function WakeBanner({ state }: { state: ConnectionState }) {
    if (state !== 'waking' && state !== 'reconnecting') return null;

    const text = state === 'waking'
        ? 'Waking up the server, this can take up to a minute on the free tier.'
        : 'Connection lost. Reconnecting…';

    return (
        <div
            role="status"
            className="flex items-center justify-center gap-2 px-4 py-2 text-xs font-mono border-b border-amber-900/60 bg-amber-950/40 text-amber-200"
        >
            <Loader2 size={14} className="animate-spin" />
            {text}
        </div>
    );
}
