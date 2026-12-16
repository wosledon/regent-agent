import { useState } from 'react';
import { Box, Stack, useTheme } from '@mui/material';
import { StatusChip, Text, designTokens, type ChipTone } from '@regent/ui-shared';
import type { PlatformComponentStatus } from '../../lib/api';

interface OperationsTopologyProps {
  components: ReadonlyArray<PlatformComponentStatus>;
  overallStatus: string;
  overallLabel: string;
  ariaLabel: string;
  statusLabel: (status: string) => string;
  formatLatency: (latency: number | null) => string;
  formatCheckedAt: (checkedAt: string | null) => string;
  selectComponentLabel: string;
}

const toneFor = (status: string): ChipTone => status === 'Operational' ? 'success' : status === 'Degraded' ? 'warning' : status === 'Down' || status === 'MajorOutage' ? 'error' : 'neutral';

export function OperationsTopology({ components, overallStatus, overallLabel, ariaLabel, statusLabel, formatLatency, formatCheckedAt, selectComponentLabel }: OperationsTopologyProps) {
  const theme = useTheme();
  const [selectedName, setSelectedName] = useState<string | null>(null);
  const [focusedName, setFocusedName] = useState<string | null>(null);
  const selected = components.find(component => component.name === selectedName);
  const center = { x: 390, y: 205 };
  const points = components.map((component, index) => {
    const angle = -Math.PI / 2 + index * Math.PI * 2 / Math.max(1, components.length);
    return { component, x: center.x + Math.cos(angle) * 255, y: center.y + Math.sin(angle) * 142 };
  });
  const overallTone = toneFor(overallStatus);
  const overallColor = overallTone === 'success' ? designTokens.color.success : overallTone === 'warning' ? designTokens.color.warning : overallTone === 'error' ? designTokens.color.error : designTokens.color.textTertiary;

  return (
    <Stack spacing={1} sx={{ height: '100%' }}>
      <Box sx={{ position: 'relative', minHeight: { xs: 320, md: 400 }, flex: 1 }}>
        <svg viewBox="0 0 780 410" width="100%" height="100%" role="group" aria-label={ariaLabel} style={{ display: 'block', minHeight: 320 }}>
          <defs><radialGradient id="ops-core"><stop offset="0%" stopColor={overallColor} stopOpacity=".16" /><stop offset="100%" stopColor={overallColor} stopOpacity="0" /></radialGradient></defs>
          <circle cx={center.x} cy={center.y} r="168" fill="url(#ops-core)" />
          {[92, 142].map(radius => <circle key={radius} cx={center.x} cy={center.y} r={radius} fill="none" stroke={theme.palette.divider} strokeWidth="1" strokeDasharray="2 8" />)}
          {points.map(({ component, x, y }) => {
            const active = selectedName === component.name;
            const color = toneFor(component.status) === 'success' ? designTokens.color.success : toneFor(component.status) === 'warning' ? designTokens.color.warning : toneFor(component.status) === 'error' ? designTokens.color.error : designTokens.color.textTertiary;
            return <g key={`link-${component.name}`}><line x1={center.x} y1={center.y} x2={x} y2={y} stroke={active ? color : theme.palette.divider} strokeWidth={active ? 2 : 1} /><circle cx={(center.x + x) / 2} cy={(center.y + y) / 2} r="3" fill={color} opacity=".8" /></g>;
          })}
          <g aria-hidden="true">
            <circle cx={center.x} cy={center.y} r="75" fill={designTokens.color.surface} stroke={overallColor} strokeWidth="1.5" />
            <circle cx={center.x} cy={center.y - 28} r="5" fill={overallColor} />
            <text aria-hidden="true" x={center.x} y={center.y + 2} textAnchor="middle" fontSize="18" fontWeight="500" fill={theme.palette.text.primary}>{overallLabel}</text>
            <text aria-hidden="true" x={center.x} y={center.y + 28} textAnchor="middle" fontSize="12" fill={theme.palette.text.secondary}>{components.length}</text>
          </g>
          {points.map(({ component, x, y }) => {
            const active = selectedName === component.name || focusedName === component.name;
            const tone = toneFor(component.status);
            const color = tone === 'success' ? designTokens.color.success : tone === 'warning' ? designTokens.color.warning : tone === 'error' ? designTokens.color.error : designTokens.color.textTertiary;
            return <g key={component.name} role="button" tabIndex={0} aria-label={`${component.name} ${formatLatency(component.latencyMs)}`} aria-description={statusLabel(component.status)} aria-pressed={active}
              onClick={() => setSelectedName(current => current === component.name ? null : component.name)}
              onFocus={() => setFocusedName(component.name)} onBlur={() => setFocusedName(null)}
              onKeyDown={event => { if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); setSelectedName(current => current === component.name ? null : component.name); } }} style={{ cursor: 'pointer', outline: 'none' }}>              <rect x={x - 76} y={y - 34} width="152" height="68" rx="10" fill={designTokens.color.surface} stroke={active ? color : theme.palette.divider} strokeWidth={active ? 2 : 1} />
              <circle cx={x - 57} cy={y - 10} r="4" fill={color} />
              <text aria-hidden="true" x={x - 45} y={y - 5} fontSize="13" fontWeight="500" fill={theme.palette.text.primary}>{component.name.length > 15 ? `${component.name.slice(0, 14)}…` : component.name} </text>
              <text aria-hidden="true" x={x - 57} y={y + 18} fontSize="11" fill={theme.palette.text.secondary}>{formatLatency(component.latencyMs)}</text>
            </g>;
          })}
        </svg>
      </Box>
      <Box sx={{ minHeight: 58, px: 2, py: 1.5, borderTop: 1, borderColor: 'divider' }} aria-live="polite">
        {selected ? <Stack direction="row" spacing={2} alignItems="center" sx={{ flexWrap: 'wrap' }}><Text variant="bodyStrong">{selected.name}</Text><StatusChip tone={toneFor(selected.status)} label={statusLabel(selected.status)} /><Text variant="caption" color="text.secondary">{formatCheckedAt(selected.checkedAt)}</Text>{selected.message ? <Text variant="caption">{selected.message}</Text> : null}</Stack>
          : <Text variant="caption" color="text.secondary">{selectComponentLabel}</Text>}
      </Box>
    </Stack>
  );
}
