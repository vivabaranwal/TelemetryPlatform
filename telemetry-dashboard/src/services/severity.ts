import { Severity } from './signalr';

export type SeverityName = 'WARNING' | 'HIGH' | 'CRITICAL';

export function severityName(severity: number): SeverityName {
    if (severity >= Severity.Critical) return 'CRITICAL';
    if (severity >= Severity.High) return 'HIGH';
    return 'WARNING';
}

/** High and Critical are both shown in red; Warning in amber. */
export function isSevere(severity: number): boolean {
    return severity >= Severity.High;
}
