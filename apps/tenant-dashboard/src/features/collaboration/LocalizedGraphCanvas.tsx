import { useId, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { CanvasSurface, Icon, SemanticIconButton, Stack, StatusDot, Text, Tooltip, designTokens, type GraphCanvasEdge, type GraphCanvasNode } from '@regent/ui-shared';
import { useDomainLabels } from '../../lib/domainLabels';
import { useTenantFormatting } from '../../hooks/useTenantFormatting';
import { localizeCollaborationSubtitle } from './localizedCollaboration';

export type LocalizedGraphCanvasNode = GraphCanvasNode & { sourceSubtitle?: string };

interface LocalizedGraphCanvasProps {
  nodes: ReadonlyArray<LocalizedGraphCanvasNode>;
  edges: ReadonlyArray<GraphCanvasEdge>;
  selectedId?: string | null;
  onSelect: (node: LocalizedGraphCanvasNode) => void;
  height?: number;
}

export function LocalizedGraphCanvas({ nodes, edges, selectedId, onSelect, height = 560 }: LocalizedGraphCanvasProps) {
  const [zoom, setZoom] = useState(1);
  const [focusedId, setFocusedId] = useState<string | null>(null);
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useTenantFormatting();
  const markerId = `arrow-${useId().replace(/:/g, '')}`;
  const legendId = `graph-legend-${useId().replace(/:/g, '')}`;
  const bounds = useMemo(() => ({
    minX: Math.min(0, ...nodes.map(node => node.x - 120)),
    minY: Math.min(0, ...nodes.map(node => node.y - 80)),
    maxX: Math.max(900, ...nodes.map(node => node.x + 240)),
    maxY: Math.max(520, ...nodes.map(node => node.y + 140))
  }), [nodes]);
  const byId = new Map(nodes.map(node => [node.id, node]));
  const localization = useMemo(() => ({ t, format, domainLabel }), [t, format, domainLabel]);
  const legend = <Stack direction="row" wrap spacing={2} alignItems="center" paddingX={2} paddingY={1.25}>
    <Stack direction="row" spacing={0.75} alignItems="center"><StatusDot shape="square" /><Text variant="caption">{t('collaborationPage.employees')}</Text></Stack>
    <Stack direction="row" spacing={0.75} alignItems="center"><StatusDot shape="square" tone="warning" /><Text variant="caption">{t('collaborationPage.groups')}</Text></Stack>
    <Stack direction="row" spacing={0.75} alignItems="center"><StatusDot shape="square" tone="success" /><Text variant="caption">{t('collaborationPage.projects')}</Text></Stack>
    <Stack direction="row" spacing={0.75} alignItems="center"><StatusDot shape="line" /><Text variant="caption">{t('collaborationPage.employeeCollaboration')}</Text></Stack>
    <Stack direction="row" spacing={0.75} alignItems="center"><StatusDot shape="dashed-line" tone="neutral" /><Text variant="caption">{t('collaborationPage.reportingAndProjectWork')}</Text></Stack>
  </Stack>;
  const toolbar = <>
    <Tooltip title={t('collaborationPage.zoomOut')}><SemanticIconButton label={t('collaborationPage.zoomOut')} onClick={() => setZoom(value => Math.max(0.6, value - 0.15))} disabled={zoom <= 0.6}>−</SemanticIconButton></Tooltip>
    <Text variant="caption" minWidth={42} align="center" numeric>{format.percent(zoom, { maximumFractionDigits: 0 })}</Text>
    <Tooltip title={t('collaborationPage.zoomIn')}><SemanticIconButton label={t('collaborationPage.zoomIn')} onClick={() => setZoom(value => Math.min(1.8, value + 0.15))} disabled={zoom >= 1.8}>+</SemanticIconButton></Tooltip>
    <Tooltip title={t('collaborationPage.resetZoom')}><SemanticIconButton label={t('collaborationPage.resetZoom')} onClick={() => setZoom(1)}><Icon name="refresh" /></SemanticIconButton></Tooltip>
  </>;

  return (
    <CanvasSurface label={t('collaborationPage.graphLabel')} descriptionId={legendId} legend={legend} toolbar={toolbar} height={height}>
      <svg
        viewBox={`${bounds.minX + (bounds.maxX - bounds.minX) * (1 - 1 / zoom) / 2} ${bounds.minY + (bounds.maxY - bounds.minY) * (1 - 1 / zoom) / 2} ${(bounds.maxX - bounds.minX) / zoom} ${(bounds.maxY - bounds.minY) / zoom}`}
        width="100%" height={height} role="group" aria-label={t('collaborationPage.graphLabel')}
        onWheel={event => { event.preventDefault(); setZoom(value => Math.max(0.6, Math.min(1.8, value + (event.deltaY < 0 ? 0.1 : -0.1)))); }}
        style={{ display: 'block', touchAction: 'none' }}
      >
        <defs><marker id={markerId} markerWidth="8" markerHeight="8" refX="7" refY="4" orient="auto"><path d="M0,0 L8,4 L0,8 Z" fill={designTokens.color.textDisabled} /></marker></defs>
        {edges.map(edge => {
          const source = byId.get(edge.source);
          const target = byId.get(edge.target);
          if (!source || !target) return null;
          const width = edge.kind === 'collaborates' ? Math.min(6, 1 + edge.weight * 0.6) : 1.5;
          const stroke = edge.kind === 'collaborates' ? designTokens.color.primary : edge.kind === 'works_on' ? designTokens.color.success : designTokens.color.textDisabled;
          return <g key={edge.id}>
            <line x1={source.x + 90} y1={source.y + 42} x2={target.x + 90} y2={target.y + 42} stroke={stroke} strokeWidth={width} strokeDasharray={edge.kind === 'reports_to' ? '6 4' : undefined} markerEnd={`url(#${markerId})`} opacity={edge.kind === 'collaborates' ? 0.75 : 0.55} />
            {edge.kind === 'collaborates' && edge.weight > 1 ? <text x={(source.x + target.x) / 2 + 90} y={(source.y + target.y) / 2 + 34} textAnchor="middle" fontSize="11" fontWeight={600} fill={designTokens.color.textSecondary}>{format.number(edge.weight)}</text> : null}
          </g>;
        })}
        {nodes.map(node => {
          const selected = selectedId === node.id;
          const focused = focusedId === node.id;
          const display = localizeCollaborationSubtitle(node.kind, node.sourceSubtitle ?? node.subtitle, localization);
          const kindColor = node.kind === 'Employee' ? designTokens.color.primary : node.kind === 'Conversation' ? designTokens.color.warning : designTokens.color.success;
          const statusColor = node.status === 'Busy' ? designTokens.color.warning : node.status === 'Blocked' ? designTokens.color.error : designTokens.color.success;
          return <g key={node.id} role="button" tabIndex={0} aria-label={t('collaborationPage.graphNodeLabel', { name: node.label, subtitle: display.subtitle })} aria-pressed={selected}
            onClick={() => onSelect(node)} onFocus={() => setFocusedId(node.id)} onBlur={() => setFocusedId(null)}
            onKeyDown={event => { if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); onSelect(node); } }} style={{ cursor: 'pointer', outline: 'none' }}>
            <rect x={node.x} y={node.y} width="180" height="84" rx="8" fill={selected ? designTokens.color.primarySoft : designTokens.color.surface} stroke={selected ? designTokens.color.primary : focused ? designTokens.color.info : designTokens.color.borderSubtle} strokeWidth={selected || focused ? 2 : 1} />
            <rect x={node.x} y={node.y + 8} width="4" height="68" rx="2" fill={kindColor} />
            <circle cx={node.x + 22} cy={node.y + 22} r="7" fill={statusColor} />
            <text x={node.x + 38} y={node.y + 27} fontSize="13" fontWeight="500" fill={designTokens.color.textPrimary}>{node.label.slice(0, 22)}</text>
            <text x={node.x + 16} y={node.y + 52} fontSize="11" fill={designTokens.color.textSecondary}>{display.subtitle.slice(0, 30)}</text>
            <text x={node.x + 16} y={node.y + 70} fontSize="10" fill={designTokens.color.textSecondary}>{t('collaborationPage.nodeStatus', { type: domainLabel(node.kind), status: domainLabel(node.status) })}</text>
          </g>;
        })}
      </svg>
    </CanvasSurface>
  );
}
