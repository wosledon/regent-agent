import { useState } from 'react';
import { Box, Stack } from '@mui/material';
import { Text } from './Text';

export interface ComparisonBarDatum {
  id: string;
  label: string;
  value: number;
  displayValue: string;
  limit?: number;
  displayLimit?: string;
}

export interface ComparisonBarChartProps {
  data: ReadonlyArray<ComparisonBarDatum>;
  ariaLabel: string;
  valueLabel?: string;
  limitLabel?: string;
}

export function ComparisonBarChart({ data, ariaLabel, valueLabel = 'Used', limitLabel = 'Budget' }: ComparisonBarChartProps) {
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const max = Math.max(1, ...data.flatMap(item => [item.value, item.limit ?? 0]));

  return (
    <Stack spacing={1.5} role="group" aria-label={ariaLabel}>
      {data.map(item => {
        const selected = selectedId === item.id;
        const usedPercent = Math.max(0, item.value / max * 100);
        const limitPercent = item.limit === undefined ? 0 : Math.max(0, item.limit / max * 100);
        const overBudget = item.limit !== undefined && item.value > item.limit;
        return (
          <Box
            component="button" type="button" key={item.id}
            aria-label={`${item.label}: ${valueLabel} ${item.displayValue}${item.displayLimit ? `, ${limitLabel} ${item.displayLimit}` : ''}`}
            aria-pressed={selected}
            onClick={() => setSelectedId(current => current === item.id ? null : item.id)}
            sx={{ display: 'block', width: '100%', border: 0, bgcolor: selected ? 'action.selected' : 'transparent', borderRadius: 1.5, p: 1.5, color: 'text.primary', cursor: 'pointer', textAlign: 'left', '&:hover': { bgcolor: 'action.hover' } }}
          >
            <Stack direction="row" spacing={1.5} sx={{ mb: 0.75, alignItems: 'baseline' }}>
              <Text variant="bodyStrong" sx={{ flex: 1, minWidth: 0 }}>{item.label}</Text>
              <Text variant="caption" color={overBudget ? 'error' : 'text.secondary'} sx={{ fontVariantNumeric: 'tabular-nums' }}>{item.displayValue}{item.displayLimit ? ` / ${item.displayLimit}` : ''}</Text>
            </Stack>
            <Box aria-hidden="true" sx={{ position: 'relative', height: 10, borderRadius: 1, bgcolor: 'action.hover', overflow: 'hidden' }}>
              <Box sx={{ position: 'absolute', inset: 0, width: `${limitPercent}%`, bgcolor: 'background.paper', borderRight: item.limit === undefined ? 0 : '2px solid', borderColor: 'border.default' }} />
              <Box sx={{ position: 'absolute', inset: 0, width: `${usedPercent}%`, bgcolor: overBudget ? 'error.main' : 'primary.main', borderRadius: 1, transition: 'width 220ms cubic-bezier(.22,1,.36,1)' }} />
            </Box>
          </Box>
        );
      })}
    </Stack>
  );
}
