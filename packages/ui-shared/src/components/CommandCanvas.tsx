import { useId, useMemo, useRef, useState, type PointerEvent as ReactPointerEvent } from 'react';
import { Box, IconButton, Stack, Tooltip, useTheme } from '@mui/material';
import { Icon, type IconName } from './Icon';
import { Text } from './Text';
import { designTokens } from '../theme/theme';

export interface CommandNode {
  id: string;
  label: string;
  kind: string;
  detail: string;
  status: string;
  x: number;
  y: number;
}

export interface CommandLink {
  source: string;
  target: string;
  kind: string;
}

export interface CommandCanvasProps {
  nodes: ReadonlyArray<CommandNode>;
  links: ReadonlyArray<CommandLink>;
  ariaLabel: string;
  kindLabel: (kind: string) => string;
  statusLabel: (status: string) => string;
  filterLabel: string;
  fitLabel: string;
  zoomInLabel: string;
  zoomOutLabel: string;
  emptyLabel: string;
}

const nodeWidth = 236;
const nodeHeight = 92;

export function CommandCanvas({ nodes, links, ariaLabel, kindLabel, statusLabel, filterLabel, fitLabel, zoomInLabel, zoomOutLabel, emptyLabel }: CommandCanvasProps) {
  const theme = useTheme();
  const patternId = `command-grid-${useId().replace(/:/g, '')}`;
  const [filter, setFilter] = useState('All');
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [zoom, setZoom] = useState(0.82);
  const [dragging, setDragging] = useState(false);
  const [pan, setPan] = useState({ x: 40, y: 40 });
  const drag = useRef<{ x: number; y: number; panX: number; panY: number } | null>(null);
  const visibleNodes = useMemo(() => filter === 'All' ? nodes : nodes.filter(node => node.kind === filter), [nodes, filter]);
  const visibleIds = new Set(visibleNodes.map(node => node.id));
  const visibleLinks = links.filter(link => visibleIds.has(link.source) && visibleIds.has(link.target));
  const byId = new Map(visibleNodes.map(node => [node.id, node]));
  const selected = visibleNodes.find(node => node.id === selectedId);
  const bounds = useMemo(() => ({
    minX: Math.min(-80, ...visibleNodes.map(node => node.x - 80)),
    minY: Math.min(-80, ...visibleNodes.map(node => node.y - 80)),
    maxX: Math.max(1100, ...visibleNodes.map(node => node.x + nodeWidth + 80)),
    maxY: Math.max(520, ...visibleNodes.map(node => node.y + nodeHeight + 80))
  }), [visibleNodes]);
  const viewWidth = 1200 / zoom;
  const viewHeight = 620 / zoom;
  const fit = () => {
    const width = Math.max(600, bounds.maxX - bounds.minX);
    const height = Math.max(320, bounds.maxY - bounds.minY);
    setZoom(Math.max(0.35, Math.min(1.1, 1200 / width, 620 / height)));
    setPan({ x: bounds.minX - (1200 / Math.max(0.35, Math.min(1.1, 1200 / width, 620 / height)) - width) / 2, y: bounds.minY });
  };
  const changeZoom = (next: number) => setZoom(Math.max(0.35, Math.min(1.8, next)));
  const pointerDown = (event: ReactPointerEvent<SVGSVGElement>) => {
    if ((event.target as Element).closest('[data-command-node]')) return;
    event.currentTarget.setPointerCapture(event.pointerId);
    drag.current = { x: event.clientX, y: event.clientY, panX: pan.x, panY: pan.y };
    setDragging(true);
  };
  const pointerMove = (event: ReactPointerEvent<SVGSVGElement>) => {
    if (!drag.current) return;
    const rect = event.currentTarget.getBoundingClientRect();
    setPan({
      x: drag.current.panX - (event.clientX - drag.current.x) * viewWidth / Math.max(1, rect.width),
      y: drag.current.panY - (event.clientY - drag.current.y) * viewHeight / Math.max(1, rect.height)
    });
  };
  const kinds = ['All', ...Array.from(new Set(nodes.map(node => node.kind)))];
  const kindIcon: Record<string, IconName> = { Employee: 'people', Project: 'projects', Action: 'approval' };
  const statusColor = (status: string) => ['Blocked', 'Failed', 'Critical', 'High'].includes(status) ? theme.palette.error.main
    : ['AtRisk', 'Busy', 'Medium'].includes(status) ? theme.palette.warning.main : theme.palette.success.main;

  return (
    <Stack spacing={1.5}>
      <Stack direction="row" spacing={1} sx={{ flexWrap: 'wrap', alignItems: 'center', justifyContent: 'space-between' }}>
        <Stack direction="row" spacing={0.75} sx={{ flexWrap: 'wrap' }} role="group" aria-label={filterLabel}>
          {kinds.map(kind => (
            <Box component="button" type="button" key={kind} aria-pressed={filter === kind} onClick={() => { setFilter(kind); setSelectedId(null); }}
              sx={{ minHeight: 32, px: 1.5, borderRadius: 5, border: 1, borderColor: filter === kind ? 'primary.main' : 'border.default', bgcolor: filter === kind ? 'primary.main' : 'background.paper', color: filter === kind ? 'primary.contrastText' : 'text.secondary', fontSize: '.75rem', fontWeight: 600, cursor: 'pointer', '&:hover': { borderColor: 'primary.main' } }}>
              {kind === 'All' ? filterLabel : kindLabel(kind)}
            </Box>
          ))}
        </Stack>
        <Stack direction="row" spacing={0.5}>
          <Tooltip title={zoomOutLabel}><IconButton aria-label={zoomOutLabel} onClick={() => changeZoom(zoom - 0.15)}><Icon name="search" /></IconButton></Tooltip>
          <Tooltip title={zoomInLabel}><IconButton aria-label={zoomInLabel} onClick={() => changeZoom(zoom + 0.15)}><Icon name="plus" /></IconButton></Tooltip>
          <Tooltip title={fitLabel}><IconButton aria-label={fitLabel} onClick={fit}><Icon name="overview" /></IconButton></Tooltip>
        </Stack>
      </Stack>
      <Box sx={{ position: 'relative', height: { xs: 420, md: 520 }, overflow: 'hidden', border: 1, borderColor: 'divider', borderRadius: 3, bgcolor: 'background.default' }}>
        <svg width="100%" height="100%" viewBox={`${pan.x} ${pan.y} ${viewWidth} ${viewHeight}`} role="img" aria-label={ariaLabel}
          onPointerDown={pointerDown} onPointerMove={pointerMove} onPointerUp={() => { drag.current = null; setDragging(false); }} onPointerCancel={() => { drag.current = null; setDragging(false); }}
          onWheel={event => { event.preventDefault(); changeZoom(zoom + (event.deltaY < 0 ? 0.1 : -0.1)); }}
          style={{ display: 'block', touchAction: 'none', cursor: dragging ? 'grabbing' : 'grab' }}>
          <defs>
            <pattern id={patternId} width="28" height="28" patternUnits="userSpaceOnUse"><circle cx="1" cy="1" r="1" fill={designTokens.color.borderDefault} /></pattern>
            <marker id={`${patternId}-arrow`} markerWidth="8" markerHeight="8" refX="7" refY="4" orient="auto"><path d="M0,0 L8,4 L0,8 Z" fill={designTokens.color.borderStrong} /></marker>
          </defs>
          <rect x={pan.x} y={pan.y} width={viewWidth} height={viewHeight} fill={`url(#${patternId})`} />
          {visibleLinks.map(link => {
            const source = byId.get(link.source); const target = byId.get(link.target);
            if (!source || !target) return null;
            const sx = source.x + nodeWidth; const sy = source.y + nodeHeight / 2; const tx = target.x; const ty = target.y + nodeHeight / 2;
            return <path key={`${link.source}-${link.target}`} d={`M ${sx} ${sy} C ${sx + 80} ${sy}, ${tx - 80} ${ty}, ${tx - 8} ${ty}`} fill="none" stroke={designTokens.color.borderStrong} strokeWidth="1.5" markerEnd={`url(#${patternId}-arrow)`} />;
          })}
          {visibleNodes.map(node => {
            const active = selectedId === node.id;
            const fill = node.kind === 'Employee' ? theme.palette.info.light : node.kind === 'Project' ? theme.palette.primary.light : theme.palette.warning.light;
            return (
              <g key={node.id} data-command-node role="button" tabIndex={0} aria-label={`${node.label}, ${kindLabel(node.kind)}, ${statusLabel(node.status)}`} aria-pressed={active}
                onClick={() => setSelectedId(current => current === node.id ? null : node.id)}
                onKeyDown={event => { if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); setSelectedId(current => current === node.id ? null : node.id); } }}
                style={{ cursor: 'pointer' }}>
                <title>{`${node.label} · ${kindLabel(node.kind)} · ${statusLabel(node.status)}`}</title>
                <rect x={node.x} y={node.y} width={nodeWidth} height={nodeHeight} rx="14" fill={fill} stroke={active ? theme.palette.primary.main : designTokens.color.borderDefault} strokeWidth={active ? 2.5 : 1} />
                <circle cx={node.x + 22} cy={node.y + 24} r="9" fill={statusColor(node.status)} />
                <text x={node.x + 40} y={node.y + 28} fontSize="12" fontWeight="600" fill={theme.palette.text.secondary}>{kindLabel(node.kind)}</text>
                <text x={node.x + 18} y={node.y + 56} fontSize="14" fontWeight="600" fill={theme.palette.text.primary}>{node.label.length > 25 ? `${node.label.slice(0, 24)}…` : node.label}</text>
                <text x={node.x + 18} y={node.y + 77} fontSize="11" fill={theme.palette.text.secondary}>{node.detail} · {statusLabel(node.status)}</text>
              </g>
            );
          })}
        </svg>
        {visibleNodes.length === 0 ? <Box sx={{ position: 'absolute', inset: 0, display: 'grid', placeItems: 'center' }}><Text color="text.secondary">{emptyLabel}</Text></Box> : null}
        {selected ? <Box sx={{ position: 'absolute', left: 12, bottom: 12, maxWidth: { xs: 'calc(100% - 96px)', sm: 360 }, p: 1.75, bgcolor: 'background.paper', border: 1, borderColor: 'divider', borderRadius: 2, boxShadow: 3 }} aria-live="polite">
          <Stack direction="row" spacing={1.5} alignItems="flex-start"><Icon name={kindIcon[selected.kind] ?? 'activity'} sx={{ color: 'primary.main' }} /><Box><Text variant="bodyStrong">{selected.label}</Text><Text variant="caption" color="text.secondary" sx={{ display: 'block' }}>{kindLabel(selected.kind)} · {statusLabel(selected.status)}</Text><Text variant="caption" sx={{ display: 'block' }}>{selected.detail}</Text></Box></Stack>
        </Box> : null}
        <Stack sx={{ position: 'absolute', right: 12, bottom: 12, bgcolor: 'background.paper', border: 1, borderColor: 'divider', borderRadius: 1.5, px: 1, py: 0.5 }}><Text variant="caption" color="text.secondary">{Math.round(zoom * 100)}%</Text></Stack>
      </Box>
    </Stack>
  );
}
