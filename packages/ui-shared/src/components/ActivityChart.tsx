import { useId, useState } from 'react';
import { Box, Stack } from '@mui/material';
import { Text } from './Text';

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
  const titleId = useId();
  const [selected, setSelected] = useState<number | null>(null);
  const max = Math.max(1, ...data.map(point => point.count));
  const active = selected === null ? null : data[selected];
  const average = data.length ? data.reduce((sum, point) => sum + point.count, 0) / data.length : 0;

  return (
    <Stack spacing={2} role="group" aria-labelledby={titleId}>
      <Stack direction="row" spacing={2} sx={{ justifyContent: 'space-between', alignItems: 'baseline' }}>
        <Text id={titleId} variant="cardTitle" component="h3">{ariaLabel}</Text>
        <Text variant="caption" color="text.secondary">{active ? `${formatDate(active.date)} · ${formatCount(active.count)}` : `${formatCount(data.reduce((sum, point) => sum + point.count, 0))} · Ø ${formatCount(Math.round(average))}`}</Text>
      </Stack>
      <Box sx={{ display: 'grid', gridTemplateColumns: `repeat(${Math.max(1, data.length)}, minmax(8px, 1fr))`, gap: { xs: 0.5, sm: 1 }, alignItems: 'end', height: 150, pt: 2, borderBottom: 1, borderColor: 'divider' }}>
        {data.map((point, index) => {
          const height = point.count === 0 ? 3 : Math.max(12, point.count / max * 100);
          return (
            <Box
              component="button" type="button" key={point.date}
              aria-label={`${formatDate(point.date)}: ${formatCount(point.count)}`}
              aria-pressed={selected === index}
              onPointerEnter={() => setSelected(index)} onPointerLeave={() => setSelected(null)}
              onFocus={() => setSelected(index)} onBlur={() => setSelected(null)}
              onClick={() => setSelected(current => current === index ? null : index)}
              sx={{ height: '100%', display: 'flex', alignItems: 'flex-end', justifyContent: 'center', border: 0, bgcolor: 'transparent', p: 0, borderRadius: 1, cursor: 'pointer', '&:hover': { bgcolor: 'action.hover' } }}
            >
              <Box sx={{ width: '100%', maxWidth: 36, height: `${height}%`, bgcolor: selected === index ? 'primary.dark' : point.count === 0 ? 'border.subtle' : 'primary.main', borderRadius: '4px 4px 0 0', opacity: selected === null || selected === index ? 1 : 0.5, transition: 'height 180ms cubic-bezier(.22,1,.36,1), background-color 120ms ease' }} />
            </Box>
          );
        })}
      </Box>
      <Stack direction="row" justifyContent="space-between"><Text variant="caption" color="text.secondary">{data[0] ? formatDate(data[0].date) : ''}</Text><Text variant="caption" color="text.secondary">{data.at(-1) ? formatDate(data.at(-1)!.date) : ''}</Text></Stack>
    </Stack>
  );
}
