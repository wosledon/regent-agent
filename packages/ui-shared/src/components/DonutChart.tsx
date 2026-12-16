import { useMemo, useState } from 'react';
import { Box, Stack } from '@mui/material';
import { Text } from './Text';

export interface DonutChartSegment {
  id: string;
  label: string;
  value: number;
  color: string;
  displayValue?: string;
}

export interface DonutChartProps {
  segments: ReadonlyArray<DonutChartSegment>;
  centerLabel: string;
  centerValue: string;
  ariaLabel: string;
  size?: number;
}

export function DonutChart({ segments, centerLabel, centerValue, ariaLabel, size = 156 }: DonutChartProps) {
  const [activeId, setActiveId] = useState<string | null>(null);
  const validSegments = useMemo(() => segments.filter(segment => Number.isFinite(segment.value) && segment.value > 0), [segments]);
  const total = validSegments.reduce((sum, segment) => sum + segment.value, 0);
  const radius = 44;
  const circumference = 2 * Math.PI * radius;
  const active = validSegments.find(segment => segment.id === activeId);
  const arcs = useMemo(() => validSegments.map((segment, index) => ({
    segment,
    length: total > 0 ? segment.value / total * circumference : 0,
    offset: validSegments.slice(0, index).reduce((sum, previous) => sum + (total > 0 ? previous.value / total * circumference : 0), 0)
  })), [validSegments, total, circumference]);

  return (
    <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2.5} alignItems="center">
      <Box sx={{ position: 'relative', width: size, height: size, flexShrink: 0 }}>
        <svg viewBox="0 0 120 120" width={size} height={size} role="img" aria-label={ariaLabel}>
          <circle cx="60" cy="60" r={radius} fill="none" stroke="currentColor" strokeWidth="12" opacity=".1" />
          {arcs.map(({ segment, length, offset }) => (
            <circle
              key={segment.id}
              cx="60" cy="60" r={radius} fill="none" stroke={segment.color} strokeWidth={activeId === segment.id ? 15 : 12}
              strokeDasharray={`${Math.max(0, length - 2)} ${circumference}`} strokeDashoffset={-offset}
              transform="rotate(-90 60 60)" strokeLinecap="butt"
              onPointerEnter={() => setActiveId(segment.id)} onPointerLeave={() => setActiveId(null)}
              style={{ transition: 'stroke-width 140ms ease' }}
            />
          ))}
        </svg>
        <Stack aria-hidden="true" spacing={0} sx={{ position: 'absolute', inset: 0, justifyContent: 'center', alignItems: 'center', pointerEvents: 'none' }}>
          <Text sx={{ fontSize: '1.35rem', fontWeight: 700, fontVariantNumeric: 'tabular-nums' }}>{active ? `${Math.round(active.value / total * 100)}%` : centerValue}</Text>
          <Text variant="caption" color="text.secondary" sx={{ textAlign: 'center', maxWidth: '10ch' }}>{active?.label ?? centerLabel}</Text>
        </Stack>
      </Box>
      <Stack component="ul" spacing={0.75} sx={{ listStyle: 'none', m: 0, p: 0, minWidth: 0, flex: 1 }}>
        {validSegments.map(segment => (
          <Box component="li" key={segment.id}>
            <Box
              component="button" type="button"
              onPointerEnter={() => setActiveId(segment.id)} onPointerLeave={() => setActiveId(null)}
              onFocus={() => setActiveId(segment.id)} onBlur={() => setActiveId(null)}
              onClick={() => setActiveId(segment.id)}
              aria-label={`${segment.label}: ${segment.displayValue ?? segment.value}`}
              aria-pressed={activeId === segment.id}
              sx={{ display: 'flex', width: '100%', minHeight: 32, gap: 1, alignItems: 'center', border: 0, p: 0.5, bgcolor: 'transparent', color: 'text.primary', borderRadius: 1, cursor: 'pointer', '&:hover': { bgcolor: 'action.hover' } }}
            >
              <Box aria-hidden="true" sx={{ width: 8, height: 8, borderRadius: '50%', bgcolor: segment.color, flexShrink: 0 }} />
              <Text variant="caption" sx={{ flex: 1, textAlign: 'left' }}>{segment.label}</Text>
              <Text variant="caption" sx={{ fontVariantNumeric: 'tabular-nums' }}>{segment.displayValue ?? segment.value}</Text>
            </Box>
          </Box>
        ))}
      </Stack>
    </Stack>
  );
}
