import { useEffect, useState } from 'react';
import { Gauge } from 'lucide-react';
import { signalRService } from '../services/signalr';
import type { MetricsFrame } from '../services/signalr';

function Stat({ label, value, title, tone = 'text-cyan-300' }: { label: string; value: string; title?: string; tone?: string }) {
    return (
        <div className="flex flex-col min-w-[64px]" title={title}>
            <span className="text-[10px] font-mono uppercase tracking-wider text-slate-500">{label}</span>
            <span className={`font-mono text-sm tabular-nums ${tone}`}>{value}</span>
        </div>
    );
}

const ms = (v: number) => (v >= 10 ? v.toFixed(0) : v.toFixed(2));

function dbLabel(frame: MetricsFrame): { text: string; tone: string } {
    switch (frame.db) {
        case 'ok': return { text: `${frame.persistedRowsTotal.toLocaleString()} rows`, tone: 'text-emerald-300' };
        case 'error': return { text: 'error', tone: 'text-red-300' };
        case 'connecting': return { text: 'connecting', tone: 'text-amber-300' };
        default: return { text: 'off', tone: 'text-slate-400' };
    }
}

/** Compact pipeline metrics, updated once per second by the server ("ReceiveMetrics"). */
export function MetricsHud() {
    const [frame, setFrame] = useState<MetricsFrame | null>(null);

    useEffect(() => signalRService.onMetrics(setFrame), []);

    if (!frame) {
        return (
            <div className="flex items-center gap-2 text-xs font-mono text-slate-500">
                <Gauge size={14} /> Pipeline metrics appear here once connected.
            </div>
        );
    }

    const db = dbLabel(frame);
    const latencyTone = frame.latencyP99Ms < 100 ? 'text-cyan-300' : 'text-amber-300';

    return (
        <div className="flex flex-wrap items-center gap-x-5 gap-y-2" aria-label="Pipeline metrics">
            <Gauge size={16} className="text-cyan-500 shrink-0" />
            <Stat label="Ingest /s" value={Math.round(frame.ingestPerSecond).toLocaleString()}
                  title="Packets accepted into the channel in the last second" />
            <Stat label="p50 ms" value={ms(frame.latencyP50Ms)} tone={latencyTone}
                  title="Median latency from channel enqueue to SignalR broadcast dispatch, last second" />
            <Stat label="p95 ms" value={ms(frame.latencyP95Ms)} tone={latencyTone} />
            <Stat label="p99 ms" value={ms(frame.latencyP99Ms)} tone={latencyTone} />
            <Stat label="Queue" value={frame.channelDepth.toLocaleString()} title="Points waiting in the channel" />
            <Stat label="Dropped" value={frame.droppedTotal.toLocaleString()}
                  tone={frame.droppedTotal > 0 ? 'text-amber-300' : 'text-cyan-300'}
                  title="Points dropped because the channel was full (since server start)" />
            <Stat label="Viewers" value={frame.connectedClients.toLocaleString()} />
            <Stat label={`DB (1 in ${frame.persistSampleEvery})`} value={db.text} tone={db.tone}
                  title="Rows stored in PostgreSQL since server start; one point in N is stored" />
        </div>
    );
}
