import { useId, useMemo, useRef, useState, type PointerEvent as ReactPointerEvent, type WheelEvent as ReactWheelEvent } from 'react';
import { Box, Stack, useTheme } from '@mui/material';
import { Icon, type IconName } from './Icon';
import { SemanticIconButton } from './IconButton';
import { Text } from './Text';
import { Tooltip } from './Tooltip';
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
  closeLabel?: string;
}

interface Point { x: number; y: number }
interface DragState {
  pointerId: number;
  startX: number;
  startY: number;
  panX: number;
  panY: number;
  nodeId?: string;
  nodeX?: number;
  nodeY?: number;
  moved: boolean;
}

const nodeWidth = 224;
const nodeHeight = 94;
const baseWidth = 1200;
const baseHeight = 620;
const minZoom = 0.35;
const maxZoom = 1.8;
const clampZoom = (value: number) => Math.max(minZoom, Math.min(maxZoom, value));

export function CommandCanvas({ nodes, links, ariaLabel, kindLabel, statusLabel, filterLabel, fitLabel, zoomInLabel, zoomOutLabel, emptyLabel, closeLabel = 'Close' }: CommandCanvasProps) {
  const theme = useTheme();
  const patternId = `command-grid-${useId().replace(/:/g, '')}`;
  const [filter, setFilter] = useState('All');
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [hoveredId, setHoveredId] = useState<string | null>(null);
  const [zoom, setZoom] = useState(1.2);
  const [pan, setPan] = useState<Point>({ x: -50, y: -30 });
  const [offsets, setOffsets] = useState<Record<string, Point>>({});
  const [dragging, setDragging] = useState(false);
  const drag = useRef<DragState | null>(null);
  const suppressClick = useRef(false);
  const visibleNodes = useMemo(() => filter === 'All' ? nodes : nodes.filter(node => node.kind === filter), [nodes, filter]);
  const positionedNodes = useMemo(() => visibleNodes.map(node => ({ ...node, x: node.x + (offsets[node.id]?.x ?? 0), y: node.y + (offsets[node.id]?.y ?? 0) })), [visibleNodes, offsets]);
  const visibleIds = useMemo(() => new Set(visibleNodes.map(node => node.id)), [visibleNodes]);
  const visibleLinks = useMemo(() => links.filter(link => visibleIds.has(link.source) && visibleIds.has(link.target)), [links, visibleIds]);
  const byId = useMemo(() => new Map(positionedNodes.map(node => [node.id, node])), [positionedNodes]);
  const selected = positionedNodes.find(node => node.id === selectedId);
  const focusId = hoveredId ?? selectedId;
  const relatedIds = useMemo(() => {
    if (!focusId) return null;
    const related = new Set([focusId]);
    for (const link of visibleLinks) {
      if (link.source === focusId) related.add(link.target);
      if (link.target === focusId) related.add(link.source);
    }
    return related;
  }, [focusId, visibleLinks]);
  const bounds = useMemo(() => ({
    minX: Math.min(-80, ...positionedNodes.map(node => node.x - 80)),
    minY: Math.min(-80, ...positionedNodes.map(node => node.y - 80)),
    maxX: Math.max(720, ...positionedNodes.map(node => node.x + nodeWidth + 80)),
    maxY: Math.max(360, ...positionedNodes.map(node => node.y + nodeHeight + 80))
  }), [positionedNodes]);
  const viewWidth = baseWidth / zoom;
  const viewHeight = baseHeight / zoom;
  const kinds = ['All', ...Array.from(new Set(nodes.map(node => node.kind)))];
  const kindIcon: Record<string, IconName> = { Employee: 'people', Project: 'projects', Action: 'approval' };
  const statusColor = (status: string) => ['Blocked', 'Failed', 'Critical', 'High'].includes(status) ? theme.palette.error.main
    : ['AtRisk', 'Busy', 'Medium'].includes(status) ? theme.palette.warning.main : theme.palette.success.main;
  const kindColor = (kind: string) => kind === 'Employee' ? theme.palette.info.main : kind === 'Project' ? theme.palette.primary.main : theme.palette.warning.main;

  const fit = () => {
    if (!positionedNodes.length) return;
    const width = Math.max(520, bounds.maxX - bounds.minX);
    const height = Math.max(300, bounds.maxY - bounds.minY);
    const nextZoom = clampZoom(Math.min(baseWidth / width, baseHeight / height) * 0.94);
    setZoom(nextZoom);
    setPan({
      x: bounds.minX - (baseWidth / nextZoom - width) / 2,
      y: bounds.minY - (baseHeight / nextZoom - height) / 2
    });
  };
  const zoomAt = (nextValue: number, clientPoint?: Point, svg?: SVGSVGElement) => {
    const nextZoom = clampZoom(nextValue);
    if (!clientPoint || !svg) {
      setZoom(nextZoom);
      return;
    }
    const rect = svg.getBoundingClientRect();
    const relativeX = (clientPoint.x - rect.left) / Math.max(1, rect.width);
    const relativeY = (clientPoint.y - rect.top) / Math.max(1, rect.height);
    const worldX = pan.x + relativeX * viewWidth;
    const worldY = pan.y + relativeY * viewHeight;
    setPan({ x: worldX - relativeX * baseWidth / nextZoom, y: worldY - relativeY * baseHeight / nextZoom });
    setZoom(nextZoom);
  };
  const pointerDown = (event: ReactPointerEvent<SVGSVGElement>) => {
    if (event.button !== 0) return;
    const nodeElement = (event.target as Element).closest('[data-command-node]');
    const nodeId = nodeElement?.getAttribute('data-node-id') ?? undefined;
    const node = nodeId ? byId.get(nodeId) : undefined;
    if (typeof event.currentTarget.setPointerCapture === 'function') event.currentTarget.setPointerCapture(event.pointerId);
    drag.current = {
      pointerId: event.pointerId, startX: event.clientX, startY: event.clientY, panX: pan.x, panY: pan.y,
      nodeId, nodeX: node?.x, nodeY: node?.y, moved: false
    };
    setDragging(true);
  };
  const pointerMove = (event: ReactPointerEvent<SVGSVGElement>) => {
    const current = drag.current;
    if (!current || current.pointerId !== event.pointerId) return;
    const rect = event.currentTarget.getBoundingClientRect();
    const dx = (event.clientX - current.startX) * viewWidth / Math.max(1, rect.width);
    const dy = (event.clientY - current.startY) * viewHeight / Math.max(1, rect.height);
    if (Math.abs(dx) + Math.abs(dy) > 3) current.moved = true;
    if (current.nodeId && current.nodeX !== undefined && current.nodeY !== undefined) {
      const source = nodes.find(node => node.id === current.nodeId);
      if (!source) return;
      setOffsets(previous => ({ ...previous, [current.nodeId!]: {
        x: current.nodeX! + dx - source.x,
        y: current.nodeY! + dy - source.y
      } }));
      return;
    }
    setPan({ x: current.panX - dx, y: current.panY - dy });
  };
  const pointerUp = (event: ReactPointerEvent<SVGSVGElement>) => {
    if (drag.current?.pointerId !== event.pointerId) return;
    suppressClick.current = drag.current.moved;
    drag.current = null;
    setDragging(false);
  };
  const wheel = (event: ReactWheelEvent<SVGSVGElement>) => {
    event.preventDefault();
    zoomAt(zoom * (event.deltaY < 0 ? 1.1 : 0.9), { x: event.clientX, y: event.clientY }, event.currentTarget);
  };
  const selectNode = (id: string) => {
    if (suppressClick.current) {
      suppressClick.current = false;
      return;
    }
    setSelectedId(current => current === id ? null : id);
  };
  const miniScale = Math.min(146 / Math.max(1, bounds.maxX - bounds.minX), 82 / Math.max(1, bounds.maxY - bounds.minY));

  return (
    <Stack spacing={1.5} sx={{ height: '100%' }}>
      <Stack direction="row" spacing={1} sx={{ flexWrap: 'wrap', alignItems: 'center', justifyContent: 'space-between' }}>
        <Stack direction="row" spacing={0.75} sx={{ flexWrap: 'wrap' }} role="group" aria-label={filterLabel}>
          {kinds.map(kind => (
            <Box component="button" type="button" key={kind} aria-pressed={filter === kind} onClick={() => { setFilter(kind); setSelectedId(null); }}
              sx={{ minHeight: 36, px: 1.5, borderRadius: 5, border: 1, borderColor: filter === kind ? 'primary.main' : 'border.default', bgcolor: filter === kind ? designTokens.color.primarySoft : 'transparent', color: filter === kind ? 'primary.main' : 'text.secondary', fontSize: '.75rem', fontWeight: 500, cursor: 'pointer', transition: 'all 150ms ease', '&:hover': { borderColor: 'primary.main', color: 'text.primary', transform: 'translateY(-1px)' } }}>
              {kind === 'All' ? filterLabel : kindLabel(kind)}
            </Box>
          ))}
        </Stack>
        <Stack direction="row" spacing={0.5} sx={{ bgcolor: 'background.paper', border: 1, borderColor: 'divider', borderRadius: 2, p: 0.25 }}>
          <Tooltip title={zoomOutLabel}><SemanticIconButton label={zoomOutLabel} onClick={() => zoomAt(zoom - 0.15)}><Box component="span" aria-hidden="true" sx={{ fontSize: 20, lineHeight: 1 }}>−</Box></SemanticIconButton></Tooltip>
          <Tooltip title={zoomInLabel}><SemanticIconButton label={zoomInLabel} onClick={() => zoomAt(zoom + 0.15)}><Icon name="plus" /></SemanticIconButton></Tooltip>
          <Tooltip title={fitLabel}><SemanticIconButton label={fitLabel} onClick={fit}><Icon name="overview" /></SemanticIconButton></Tooltip>
        </Stack>
      </Stack>
      <Box sx={{ position: 'relative', flex: 1, minHeight: { xs: 430, md: 520 }, overflow: 'hidden', border: 1, borderColor: 'divider', borderRadius: 3, bgcolor: 'background.default' }}>
        <svg width="100%" height="100%" viewBox={`${pan.x} ${pan.y} ${viewWidth} ${viewHeight}`} role="group" aria-label={ariaLabel}
          onPointerDown={pointerDown} onPointerMove={pointerMove} onPointerUp={pointerUp} onPointerCancel={pointerUp}
          onWheel={wheel} style={{ display: 'block', touchAction: 'none', cursor: dragging ? 'grabbing' : 'grab' }}>
          <defs>
            <pattern id={patternId} width="32" height="32" patternUnits="userSpaceOnUse"><circle cx="1" cy="1" r="1" fill={designTokens.color.borderDefault} opacity="0.55" /></pattern>
            <marker id={`${patternId}-arrow`} markerWidth="8" markerHeight="8" refX="7" refY="4" orient="auto"><path d="M0,0 L8,4 L0,8 Z" fill={designTokens.color.borderStrong} /></marker>
          </defs>
          <rect x={pan.x} y={pan.y} width={viewWidth} height={viewHeight} fill={`url(#${patternId})`} />
          {visibleLinks.map(link => {
            const source = byId.get(link.source); const target = byId.get(link.target);
            if (!source || !target) return null;
            const sx = source.x + nodeWidth; const sy = source.y + nodeHeight / 2; const tx = target.x; const ty = target.y + nodeHeight / 2;
            const active = focusId === link.source || focusId === link.target;
            return <path key={`${link.source}-${link.target}-${link.kind}`} d={`M ${sx} ${sy} C ${sx + 88} ${sy}, ${tx - 88} ${ty}, ${tx - 8} ${ty}`} fill="none" stroke={active ? designTokens.color.primary : designTokens.color.borderStrong} strokeWidth={active ? 2.5 : 1.25} opacity={relatedIds && !active ? 0.16 : 0.8} markerEnd={`url(#${patternId}-arrow)`} />;
          })}
          {positionedNodes.map(node => {
            const active = selectedId === node.id || hoveredId === node.id;
            const related = !relatedIds || relatedIds.has(node.id);
            const color = kindColor(node.kind);
            return (
              <g key={node.id} data-command-node data-node-id={node.id} role="button" tabIndex={0} aria-label={`${kindLabel(node.kind)}, ${node.label}, ${node.detail}, ${statusLabel(node.status)}`} aria-pressed={active}
                onClick={() => selectNode(node.id)}
                onPointerEnter={() => setHoveredId(node.id)} onPointerLeave={() => setHoveredId(null)}
                onFocus={() => setHoveredId(node.id)} onBlur={() => setHoveredId(null)}
                onKeyDown={event => { if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); setSelectedId(current => current === node.id ? null : node.id); } }}
                style={{ cursor: dragging ? 'grabbing' : 'pointer', opacity: related ? 1 : 0.24 }}>                <rect x={node.x} y={node.y + 5} width={nodeWidth} height={nodeHeight} rx="13" fill={designTokens.color.navBackground} opacity="0.55" />
                <rect x={node.x} y={node.y} width={nodeWidth} height={nodeHeight} rx="13" fill={designTokens.color.surface} stroke={active ? color : designTokens.color.borderDefault} strokeWidth={active ? 2.5 : 1} />
                <rect x={node.x} y={node.y} width="4" height={nodeHeight} rx="2" fill={color} />
                <circle cx={node.x + 23} cy={node.y + 24} r="5" fill={statusColor(node.status)} />
                <text aria-hidden="true" x={node.x + 37} y={node.y + 28} fontSize="12" fontWeight="500" fill={color}>{kindLabel(node.kind)} </text>
                <text aria-hidden="true" x={node.x + 18} y={node.y + 56} fontSize="15" fontWeight="500" fill={theme.palette.text.primary}>{node.label.length > 24 ? `${node.label.slice(0, 23)}…` : node.label} </text>
                <text aria-hidden="true" x={node.x + 18} y={node.y + 78} fontSize="11" fill={theme.palette.text.secondary}>{node.detail.length > 31 ? `${node.detail.slice(0, 30)}…` : node.detail} · {statusLabel(node.status)}</text>
              </g>
            );
          })}
        </svg>
        {visibleNodes.length === 0 ? <Box sx={{ position: 'absolute', inset: 0, display: 'grid', placeItems: 'center' }}><Text color="text.secondary">{emptyLabel}</Text></Box> : null}
        {selected ? <Box sx={{ position: 'absolute', left: 16, bottom: 16, width: { xs: 'calc(100% - 32px)', sm: 340 }, p: 2, bgcolor: 'background.paper', border: 1, borderColor: 'primary.main', borderRadius: 2, boxShadow: 3 }} aria-live="polite">
          <Stack direction="row" spacing={1.5} alignItems="flex-start">
            <Box sx={{ width: 36, height: 36, borderRadius: 2, display: 'grid', placeItems: 'center', bgcolor: 'action.selected', color: kindColor(selected.kind), flexShrink: 0 }}><Icon name={kindIcon[selected.kind] ?? 'activity'} /></Box>
            <Box sx={{ minWidth: 0, flex: 1 }}><Text variant="bodyStrong">{selected.label}</Text><Text variant="caption" color="text.secondary" sx={{ display: 'block' }}>{kindLabel(selected.kind)} · {statusLabel(selected.status)}</Text><Text variant="caption" sx={{ display: 'block', mt: 0.5 }}>{selected.detail}</Text></Box>
            <SemanticIconButton label={closeLabel} onClick={() => setSelectedId(null)} sx={{ width: 32, height: 32 }}><Icon name="close" sx={{ fontSize: 17 }} /></SemanticIconButton>
          </Stack>
        </Box> : null}
        <Box aria-hidden="true" sx={{ position: 'absolute', right: 16, bottom: 16, width: 150, height: 86, bgcolor: 'rgba(8,13,11,.88)', border: 1, borderColor: 'divider', borderRadius: 2, overflow: 'hidden', display: { xs: 'none', md: 'block' } }}>
          <svg width="150" height="86" viewBox={`${bounds.minX} ${bounds.minY} ${bounds.maxX - bounds.minX} ${bounds.maxY - bounds.minY}`}>
            {positionedNodes.map(node => <rect key={node.id} x={node.x} y={node.y} width={nodeWidth} height={nodeHeight} rx="20" fill={kindColor(node.kind)} opacity={selectedId === node.id ? 1 : 0.55} />)}
            <rect x={pan.x} y={pan.y} width={viewWidth} height={viewHeight} fill="none" stroke={designTokens.color.textPrimary} strokeWidth={3 / miniScale} opacity="0.7" />
          </svg>
        </Box>
        <Stack sx={{ position: 'absolute', right: 16, top: 16, bgcolor: 'background.paper', border: 1, borderColor: 'divider', borderRadius: 1.5, px: 1.25, py: 0.5 }}><Text variant="mono" color="text.secondary">{Math.round(zoom * 100)}%</Text></Stack>
      </Box>
    </Stack>
  );
}
