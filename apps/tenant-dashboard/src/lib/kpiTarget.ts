const achievedStatuses = new Set(['on track', 'ontrack', 'healthy', 'achieved', 'met', 'success', 'active', 'pass', 'passed']);
const missedStatuses = new Set(['at risk', 'atrisk', 'warning', 'off track', 'offtrack', 'critical', 'failed', 'failure', 'breach', 'blocked', 'fail']);

export function authoritativeKpiTargetStatus(status: string): boolean | null {
  const normalized = status.trim().toLowerCase();
  if (achievedStatuses.has(normalized)) return true;
  if (missedStatuses.has(normalized)) return false;
  return null;
}

function finiteNumber(value: string): number | null {
  if (!value.trim()) return null;
  const parsed = Number(value);
  return Number.isFinite(parsed) ? parsed : null;
}

export function meetsKpiTarget(value: number, target: string): boolean | null {
  const normalized = target.trim().toLowerCase();
  if (!normalized) return null;
  const range = normalized.match(/^(.+?)\s*(?:\.\.|–|—)\s*(.+)$/);
  if (range) {
    const minimum = finiteNumber(range[1]);
    const maximum = finiteNumber(range[2]);
    return minimum !== null && maximum !== null ? value >= minimum && value <= maximum : null;
  }
  const comparator = normalized.match(/^(>=|<=|==|=|>|<)\s*(.+)$/);
  const threshold = finiteNumber(comparator?.[2] ?? normalized);
  if (threshold === null) return null;
  switch (comparator?.[1]) {
    case '>=': return value >= threshold;
    case '<=': return value <= threshold;
    case '>': return value > threshold;
    case '<': return value < threshold;
    case '==':
    case '=': return value === threshold;
    default: return value >= threshold;
  }
}

export function kpiIsOnTarget(value: number, target: string, status: string): boolean | null {
  return authoritativeKpiTargetStatus(status) ?? meetsKpiTarget(value, target);
}
