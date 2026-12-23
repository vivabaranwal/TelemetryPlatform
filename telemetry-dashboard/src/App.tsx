import { useEffect, useState, useRef } from 'react';
import { signalRService } from './services/signalr';
import type { ConnectionState } from './services/signalr';
import { StreamingChart } from './components/StreamingChart';
import { AlertFeed } from './components/AlertFeed';
import { SimulationButton } from './components/SimulationButton';
import { ConnectionPill } from './components/ConnectionPill';
import { WakeBanner } from './components/WakeBanner';
import { MetricsHud } from './components/MetricsHud';
import { Activity } from 'lucide-react';

// Sensor configuration — includes per-sensor threshold values for chart overlays.
// criticalThreshold matches the AnomalyDetectionService absolute threshold in the backend.
const SENSORS = [
  {
    id: 0, title: 'Hydraulic Pump A',
    criticalThreshold: 3500, normalRange: { min: 1500, max: 2500 }, unit: 'psi',
  },
  {
    id: 1, title: 'Fuel Regulator 1',
    criticalThreshold: 1800, normalRange: { min: 1200, max: 1800 }, unit: 'g/s',
  },
  {
    id: 2, title: 'Landing Gear Actuator',
    criticalThreshold: 3200, normalRange: { min: 1400, max: 2200 }, unit: 'mm',
  },
  {
    id: 3, title: 'Hydraulic Pump B',
    criticalThreshold: 3500, normalRange: { min: 1500, max: 2500 }, unit: 'psi',
  },
  {
    id: 4, title: 'Fuel Regulator 2',
    criticalThreshold: 1800, normalRange: { min: 1200, max: 1800 }, unit: 'g/s',
  },
  {
    id: 5, title: 'Aileron Actuator L',
    criticalThreshold: 3000, normalRange: { min: 1400, max: 2200 }, unit: 'mm',
  },
];

function App() {
  const [connection, setConnection] = useState<ConnectionState>(signalRService.getState());
  const [msgCount, setMsgCount] = useState(0);
  const msgCountRef = useRef(0);

  useEffect(() => {
    const offState = signalRService.onState(setConnection);
    void signalRService.connect();

    // Sync ref to state every 100ms to avoid React render queue starvation
    const intervalId = setInterval(() => {
      setMsgCount(msgCountRef.current);
    }, 100);

    // Global listener for raw telemetry packets. Charts receive them through a DOM
    // event so packets never trigger React renders.
    const unsubscribe = signalRService.onTelemetry((packet) => {
      msgCountRef.current++;
      window.dispatchEvent(new CustomEvent('telemetry-packet', { detail: packet }));
    });

    return () => {
      offState();
      unsubscribe();
      clearInterval(intervalId);
    };
  }, []);

  return (
    <div className="flex h-screen overflow-hidden bg-slate-950">
      {/* Copyright footer — fixed to viewport bottom, never shifts layout */}
      <footer className="fixed bottom-0 left-0 right-0 z-40 border-t border-slate-800 bg-slate-950/80 backdrop-blur-sm py-1 text-center">
        <span className="text-xs text-slate-500 font-mono">
          Made by Viva Baranwal for HAL &copy; 2026
        </span>
      </footer>

      {/* Main Content Area */}
      <div className="flex-1 flex flex-col min-w-0">
        <WakeBanner state={connection} />

        {/* Top bar */}
        <header className="border-b border-slate-800 bg-slate-900/50 backdrop-blur-md px-6 py-3 shrink-0">
          <div className="flex flex-wrap items-center justify-between gap-4">
            <div className="flex items-center gap-3">
              <Activity className="text-cyan-500" size={20} />
              <h1 className="font-mono text-sm uppercase tracking-widest text-slate-200">
                HAL Aerospace Telemetry
              </h1>
              <ConnectionPill state={connection} />
            </div>

            <div className="flex items-center gap-2">
              <span className="text-xs font-mono text-slate-500 uppercase">Packets drawn</span>
              <span className="font-mono text-sm text-cyan-400 tabular-nums">{msgCount.toLocaleString()}</span>
            </div>
          </div>

          <div className="mt-3 flex flex-wrap items-start gap-6">
            <SimulationButton connection={connection} />
            <p className="flex-1 min-w-[260px] text-xs text-slate-400 leading-relaxed">
              <span className="text-slate-200 font-semibold">What you're looking at: </span>
              press Start and ten simulated aircraft sensors stream 1,000 readings per second into a .NET 8
              pipeline. Every reading is checked for anomalies (rolling z-score plus an absolute limit);
              one in ten is drawn below for six of the sensors, alerts appear on the right, and the
              triangle on each chart opens its warning history with Excel export.
            </p>
          </div>

          <div className="mt-3 pt-3 border-t border-slate-800/70">
            <MetricsHud />
          </div>
        </header>

        {/* Charts Grid */}
        <main className="flex-1 p-6 pb-10 overflow-y-auto">
          <div className="grid grid-cols-1 lg:grid-cols-2 xl:grid-cols-3 gap-6">
            {SENSORS.map(sensor => (
              <StreamingChart
                key={sensor.id}
                sensorId={sensor.id}
                title={sensor.title}
                maxPoints={200}
                accentColor="#22d3ee"
                criticalThreshold={sensor.criticalThreshold}
                normalRange={sensor.normalRange}
                unit={sensor.unit}
              />
            ))}
          </div>
        </main>
      </div>

      {/* Right Sidebar - Alert Feed */}
      <aside className="w-80 shrink-0 hidden md:block">
        <AlertFeed />
      </aside>
    </div>
  );
}

export default App;
