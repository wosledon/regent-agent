import { useState } from 'react';
import { Box, IconButton, Stack, Tooltip } from '@mui/material';
import { Icon, Text, designTokens } from '@regent/ui-shared';
import { useTranslation } from 'react-i18next';
import { useDomainLabels } from '../../lib/domainLabels';

export type WorkflowStepState = 'Completed' | 'Running' | 'Pending';

export interface WorkflowCanvasProps {
  steps: ReadonlyArray<string>;
  currentStep: number;
}

const nodeWidth = 220;
const nodeHeight = 92;
const columnGap = 72;
const rowGap = 64;
const columns = 3;

export function WorkflowCanvas({ steps, currentStep }: WorkflowCanvasProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const [selected, setSelected] = useState<number | null>(null);
  const [focused, setFocused] = useState<number | null>(null);
  const [zoom, setZoom] = useState(1);
  const selectedIndex = selected ?? Math.min(Math.max(0, currentStep), Math.max(0, steps.length - 1));
  const rows = Math.max(1, Math.ceil(steps.length / columns));
  const width = columns * nodeWidth + (columns - 1) * columnGap;
  const height = rows * nodeHeight + (rows - 1) * rowGap;
  const stateFor = (index: number): WorkflowStepState => index < currentStep ? 'Completed' : index === currentStep ? 'Running' : 'Pending';
  const position = (index: number) => ({ x: (index % columns) * (nodeWidth + columnGap), y: Math.floor(index / columns) * (nodeHeight + rowGap) });
  const colors = {
    Completed: { fill: designTokens.color.accentSoft, stroke: designTokens.color.success },
    Running: { fill: designTokens.color.primarySoft, stroke: designTokens.color.primary },
    Pending: { fill: designTokens.color.surfaceHover, stroke: designTokens.color.borderDefault }
  };

  return (
    <Stack spacing={1.5}>
      <Stack direction="row" spacing={1} alignItems="center" justifyContent="space-between">
        <Text variant="caption" color="text.secondary">{t('workflowsPage.canvasHint')}</Text>
        <Stack direction="row" spacing={0.5}>
          <Tooltip title={t('common.zoomOut')}><IconButton aria-label={t('common.zoomOut')} onClick={() => setZoom(value => Math.max(0.6, value - 0.15))}><Box component="span" aria-hidden="true" sx={{ fontSize: 20, lineHeight: 1 }}>−</Box></IconButton></Tooltip>
          <Tooltip title={t('common.zoomIn')}><IconButton aria-label={t('common.zoomIn')} onClick={() => setZoom(value => Math.min(1.6, value + 0.15))}><Icon name="plus" /></IconButton></Tooltip>
          <Tooltip title={t('common.fit')}><IconButton aria-label={t('common.fit')} onClick={() => setZoom(1)}><Icon name="overview" /></IconButton></Tooltip>
        </Stack>
      </Stack>
      <Box sx={{ overflow: 'auto', border: 1, borderColor: 'divider', borderRadius: 2, bgcolor: 'background.default' }}>
        <svg
          viewBox={`0 0 ${width / zoom} ${height / zoom}`} width="100%" height={Math.max(260, height / zoom)}
          role="group" aria-label={t('workflowsPage.canvas')} style={{ minWidth: 680 / zoom, display: 'block' }}
        >
          <defs>
            <marker id="workflow-arrow" markerWidth="8" markerHeight="8" refX="7" refY="4" orient="auto"><path d="M0,0 L8,4 L0,8 Z" fill={designTokens.color.borderControl} /></marker>
          </defs>
          {steps.slice(0, -1).map((step, index) => {
            const from = position(index);
            const to = position(index + 1);
            const sameRow = from.y === to.y;
            const path = sameRow
              ? `M ${from.x + nodeWidth} ${from.y + nodeHeight / 2} H ${to.x - 12}`
              : `M ${from.x + nodeWidth} ${from.y + nodeHeight / 2} H ${from.x + nodeWidth + 30} V ${to.y + nodeHeight / 2} H ${to.x - 12}`;
            return <path key={`${step}-${index}`} d={path} fill="none" stroke={designTokens.color.borderControl} strokeWidth="1.5" markerEnd="url(#workflow-arrow)" />;
          })}
          {steps.map((step, index) => {
            const { x, y } = position(index);
            const state = stateFor(index);
            const palette = colors[state];
            const active = index === selectedIndex || index === focused;
            return (
              <g
                key={`${step}-${index}`} role="button" tabIndex={0}
                aria-label={`${index + 1}. ${step}. ${domainLabel(state)}`} aria-pressed={active}
                onClick={() => setSelected(index)}
                onFocus={() => setFocused(index)} onBlur={() => setFocused(null)}
                onKeyDown={event => { if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); setSelected(index); } }}
                style={{ cursor: 'pointer' }}
              >
                <title>{`${index + 1}. ${step} · ${domainLabel(state)}`}</title>
                <rect x={x} y={y} width={nodeWidth} height={nodeHeight} rx="14" fill={palette.fill} stroke={active ? designTokens.color.primary : palette.stroke} strokeWidth={active ? 2.5 : 1.5} />
                <circle cx={x + 24} cy={y + 26} r="10" fill={palette.stroke} />
                <text x={x + 24} y={y + 30} textAnchor="middle" fontSize="11" fontWeight="700" fill={designTokens.color.background}>{index + 1}</text>
                <text x={x + 44} y={y + 30} fontSize="13" fontWeight="500" fill={designTokens.color.textPrimary}>{step.length > 20 ? `${step.slice(0, 19)}…` : step}</text>
                <text x={x + 20} y={y + 64} fontSize="12" fill={designTokens.color.textSecondary}>{domainLabel(state)}</text>
                <text x={x + 20} y={y + 82} fontSize="10" fill={designTokens.color.textTertiary}>{t('workflowsPage.canvasStep', { index: index + 1, total: steps.length })}</text>
              </g>
            );
          })}
        </svg>
      </Box>
      <Box sx={{ p: 2, border: 1, borderColor: 'divider', borderRadius: 2, bgcolor: 'background.paper' }} aria-live="polite">
        <Stack direction="row" spacing={1.5} alignItems="center">
          <Icon name={stateFor(selectedIndex) === 'Completed' ? 'check' : stateFor(selectedIndex) === 'Running' ? 'clock' : 'workflow'} sx={{ color: stateFor(selectedIndex) === 'Running' ? 'primary.main' : 'text.secondary' }} />
          <Box><Text variant="bodyStrong">{selectedIndex + 1}. {steps[selectedIndex]}</Text><Text variant="caption" color="text.secondary">{t('workflowsPage.canvasStep', { index: selectedIndex + 1, total: steps.length })} · {domainLabel(stateFor(selectedIndex))}</Text></Box>
        </Stack>
      </Box>
    </Stack>
  );
}
