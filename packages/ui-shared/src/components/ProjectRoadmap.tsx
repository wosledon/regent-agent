import { useState } from 'react';
import { Box, Stack } from '@mui/material';
import { Text } from './Text';

export interface RoadmapProject {
  id: string;
  name: string;
  owner: string;
  stage: string;
  health: string;
  targetAt: string;
  spentMinor: number | string | null;
  budgetMinor: number | string | null;
  currency: string;
}

export interface ProjectRoadmapProps {
  projects: ReadonlyArray<RoadmapProject>;
  ariaLabel: string;
  formatDate: (date: string) => string;
  formatMoney: (value: number | string | null, currency: string) => string;
  formatPercent: (value: number | null) => string;
  healthLabel: (health: string) => string;
  stageLabel: (stage: string) => string;
  budgetLabel: string;
  stageHeaderLabel?: string;
}

const stages = ['Proposed', 'Approved', 'Active', 'BriefReady', 'Building', 'Verifying', 'Releasing', 'Live', 'Iterating', 'Completed'];

export function ProjectRoadmap({ projects, ariaLabel, formatDate, formatMoney, formatPercent, healthLabel, stageLabel, budgetLabel, stageHeaderLabel = 'Stage' }: ProjectRoadmapProps) {
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const sorted = [...projects].sort((left, right) => Date.parse(left.targetAt) - Date.parse(right.targetAt));
  const selected = sorted.find(project => project.id === selectedId);

  return (
    <Stack spacing={2} role="group" aria-label={ariaLabel}>
      <Box sx={{ overflowX: 'auto' }}>
        <Box sx={{ minWidth: 720 }}>
          <Stack direction="row" sx={{ px: 2, py: 1, borderBottom: 1, borderColor: 'divider', color: 'text.secondary' }}>
            <Text variant="caption" sx={{ width: '28%' }}>{ariaLabel}</Text>
            <Text variant="caption" sx={{ flex: 1 }}>{stageHeaderLabel}</Text>
            <Text variant="caption" sx={{ width: 120, textAlign: 'right' }}>{budgetLabel}</Text>
          </Stack>
          {sorted.map(project => {
            const stageIndex = Math.max(0, stages.indexOf(project.stage));
            const progress = (stageIndex + 1) / stages.length * 100;
            const spent = project.spentMinor === null ? null : Number(project.spentMinor);
            const budget = project.budgetMinor === null ? null : Number(project.budgetMinor);
            const used = spent !== null && budget !== null && Number.isFinite(spent) && Number.isFinite(budget) && budget > 0 ? spent / budget : null;
            const over = used !== null && used > 1;
            const active = selectedId === project.id;
            return (
              <Box
                component="button" type="button" key={project.id} aria-pressed={active}
                aria-label={`${project.name}, ${healthLabel(project.health)}, ${formatDate(project.targetAt)}`}
                onMouseEnter={() => setSelectedId(project.id)} onMouseLeave={() => setSelectedId(null)}
                onFocus={() => setSelectedId(project.id)} onBlur={() => setSelectedId(null)}
                onClick={() => setSelectedId(current => current === project.id ? null : project.id)}
                sx={{ display: 'grid', gridTemplateColumns: '28% minmax(0,1fr) 120px', gap: 2, width: '100%', alignItems: 'center', px: 2, py: 1.75, border: 0, borderBottom: 1, borderColor: 'divider', bgcolor: active ? 'action.selected' : 'transparent', color: 'text.primary', textAlign: 'left', cursor: 'pointer', '&:hover': { bgcolor: 'action.hover' } }}
              >
                <Stack spacing={0.25} sx={{ minWidth: 0 }}>
                  <Text variant="bodyStrong" sx={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{project.name}</Text>
                  <Text variant="caption" color="text.secondary">{project.owner} · {formatDate(project.targetAt)}</Text>
                </Stack>
                <Stack spacing={0.75}>
                  <Stack direction="row" justifyContent="space-between"><Text variant="caption">{stageLabel(project.stage)}</Text><Text variant="caption" color="text.secondary">{healthLabel(project.health)}</Text></Stack>
                  <Box aria-hidden="true" sx={{ position: 'relative', height: 6, borderRadius: 3, bgcolor: 'border.subtle' }}>
                    <Box sx={{ width: `${progress}%`, height: '100%', borderRadius: 3, bgcolor: project.health === 'blocked' || project.health === 'failed' ? 'error.main' : project.health === 'at_risk' ? 'warning.main' : 'success.main' }} />
                    {[20, 40, 60, 80].map(mark => <Box key={mark} sx={{ position: 'absolute', left: `${mark}%`, top: 0, width: 1, height: 6, bgcolor: 'background.paper' }} />)}
                  </Box>
                </Stack>
                <Stack spacing={0.25} sx={{ textAlign: 'right' }}>
                  <Text variant="caption" color={over ? 'error' : 'text.secondary'}>{formatPercent(used)}</Text>
                  <Text variant="caption" color="text.secondary">{formatMoney(project.spentMinor, project.currency)}</Text>
                </Stack>
              </Box>
            );
          })}
        </Box>
      </Box>
      {selected ? (
        <Box sx={{ p: 2, bgcolor: 'action.selected', border: 1, borderColor: 'divider', borderRadius: 2 }} aria-live="polite">
          <Stack direction="row" spacing={2} sx={{ justifyContent: 'space-between', flexWrap: 'wrap' }}>
            <Box><Text variant="bodyStrong">{selected.name}</Text><Text variant="caption" color="text.secondary" sx={{ display: 'block' }}>{selected.owner} · {stageLabel(selected.stage)} · {healthLabel(selected.health)}</Text></Box>
            <Stack direction="row" spacing={3}>
              <Box><Text variant="caption" color="text.secondary">{formatPercent(selected.spentMinor !== null && selected.budgetMinor && Number(selected.budgetMinor) > 0 ? Number(selected.spentMinor) / Number(selected.budgetMinor) : null)}</Text><Text variant="caption" sx={{ display: 'block' }}>{formatMoney(selected.spentMinor, selected.currency)} / {formatMoney(selected.budgetMinor, selected.currency)}</Text></Box>
              <Box><Text variant="caption" color="text.secondary">{formatDate(selected.targetAt)}</Text><Text variant="caption" sx={{ display: 'block' }}>{healthLabel(selected.health)}</Text></Box>
            </Stack>
          </Stack>
        </Box>
      ) : null}
    </Stack>
  );
}
