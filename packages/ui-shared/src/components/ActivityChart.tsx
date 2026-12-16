import { useId, useMemo, useState } from 'react';
import { Box, Stack, useTheme } from '@mui/material';
import { Text } from './Text';
import { designTokens } from '../theme/theme';

export interface ActivityPoint {
  date: string;
  count: number;
}

export interface ActivityChartProps {
  data: ReadonlyArray<ActivityPoint>;
  ariaLabel: string;
  formatDate: (date: string) => string;
  formatCount: (count: number) => string;
}

export function ActivityChart({ data, ariaLabel, formatDate, formatCount }: ActivityChartProps) {
  const theme = useTheme();
  const titleId = useId();
  const gradientId = `activity-${useId().replace(/:/g, '')}`;
  const [selected, setSelected] = useState<number | null>(null);
  const max = Math.max(1, ...data.map(point => point.count));
  const active = selected === null ? null : data[selected];
  const average = data.length ? data.reduce((sum, point) => sum + point.count, 0) / data.length : 0;
  const points = useMemo(() => data.map((point, index) => ({
    ...point,
    x: data.length === 1 ? 360 : 24 + index * (672 / (data.length - 1)),
    y: 184 - point.count / max * 142
  })), [data, max]);
  const line = points.map((point, index) => `${index ? 'L' : 'M'} ${point.x.toFixed(1)} ${point.y.toFixed(1)}`).join(' ');
  const area = points.length ? `${line} L ${points.at(-1)!.x.toFixed(1)} 184 L ${points[0].x.toFixed(1)} 184 Z` : '';
  const activePoint = selected === null ? null : points[selected];

  return (
    <Stack spacing={1.5} role="group" aria-labelledby={titleId}>
      <Stack direction="row" spacing={2} sx={{ justifyContent: 'space-between', alignItems: 'flex-start' }}>
        <Box><Text id={titleId} variant="cardTitle" component="h3">{ariaLabel}</Text><Text variant="caption" color="text.secondary" sx={{ display: 'block', mt: 0.5 }}>{data[0] ? `${formatDate(data[0].date)} — ${formatDate(data.at(-1)!.date)}` : ''}</Text></Box>
        <Box sx={{ textAlign: 'right' }}><Text variant="metric" component="p">{formatCount(active?.count ?? data.reduce((sum, point) => sum + point.count, 0))}</Text><Text variant="caption" color="text.secondary">{active ? formatDate(active.date) : `Ø ${formatCount(Math.round(average))}`}</Text></Box>
      </Stack>
      <Box sx={{ position: 'relative', width: '100%', minHeight: 220 }}>
        <svg viewBox="0 0 720 224" width="100%" height="224" role="group" aria-label={ariaLabel} style={{ display: 'block', overflow: 'visible' }}>
          <defs><linearGradient id={gradientId} x1="0" y1="0" x2="0" y2="1"><stop offset="0%" stopColor={designTokens.color.primary} stopOpacity="0.28" /><stop offset="100%" stopColor={designTokens.color.primary} stopOpacity="0" /></linearGradient></defs>
          {[42, 89, 136, 184].map(y => <line key={y} x1="24" x2="696" y1={y} y2={y} stroke={theme.palette.divider} strokeWidth="1" strokeDasharray={y === 184 ? undefined : '3 7'} />)}
          {area ? <path d={area} fill={`url(#${gradientId})`} /> : null}
          {line ? <path d={line} fill="none" stroke={designTokens.color.primary} strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round" /> : null}
          {activePoint ? <g aria-hidden="true"><line x1={activePoint.x} x2={activePoint.x} y1="30" y2="184" stroke={designTokens.color.primary} strokeOpacity="0.45" strokeDasharray="3 4" /><circle cx={activePoint.x} cy={activePoint.y} r="9" fill={designTokens.color.primarySoft} stroke={designTokens.color.primary} strokeWidth="2" /></g> : null}
          {points.map((point, index) => <g key={point.date} role="button" tabIndex={0} aria-label={`${formatDate(point.date)}: ${formatCount(point.count)}`} aria-pressed={selected === index}
            onPointerEnter={() => setSelected(index)} onPointerLeave={() => setSelected(null)} onFocus={() => setSelected(index)} onBlur={() => setSelected(null)} onClick={() => setSelected(current => current === index ? null : index)}
            onKeyDown={event => { if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); setSelected(current => current === index ? null : index); } }} style={{ cursor: 'pointer', outline: 'none' }}>
            <rect x={point.x - 15} y="20" width="30" height="178" fill="transparent" />
            <circle cx={point.x} cy={point.y} r={selected === index ? 4.5 : 3} fill={designTokens.color.background} stroke={designTokens.color.primary} strokeWidth="2" />
          </g>)}
          <text x="24" y="214" fontSize="11" fill={theme.palette.text.secondary}>{data[0] ? formatDate(data[0].date) : ''}</text>
          <text x="696" y="214" textAnchor="end" fontSize="11" fill={theme.palette.text.secondary}>{data.at(-1) ? formatDate(data.at(-1)!.date) : ''}</text>
        </svg>
      </Box>
    </Stack>
  );
}
