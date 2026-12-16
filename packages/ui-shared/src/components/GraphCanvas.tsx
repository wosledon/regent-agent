import { useId, useMemo, useRef, useState, type PointerEvent as ReactPointerEvent } from 'react';
import { Box, IconButton, Tooltip, useTheme } from '@mui/material';
import { Icon } from './Icon';

export interface GraphCanvasNode {
  id: string;
  label: string;
  subtitle: string;
  x: number;
  y: number;
  kind: 'Employee' | 'Conversation' | 'Project';
  status: string;
}

export interface GraphCanvasEdge {
  id: string;
  source: string;
  target: string;
  kind: string;
  weight: number;
  label: string;
}

export interface GraphCanvasProps {
  nodes: ReadonlyArray<GraphCanvasNode>;
  edges: ReadonlyArray<GraphCanvasEdge>;
  selectedId?: string | null;
  onSelect: (node: GraphCanvasNode) => void;
  height?: number;
  ariaLabel?: string;
}

export function GraphCanvas({ nodes, edges, selectedId, onSelect, height = 560, ariaLabel = 'Organization collaboration graph' }: GraphCanvasProps) {
  const [zoom, setZoom] = useState(1);
  const [focusedId, setFocusedId] = useState<string | null>(null);
  const [pan, setPan] = useState({ x: 0, y: 0 });
  const [dragging, setDragging] = useState(false);
  const dragOrigin = useRef<{ x: number; y: number; panX: number; panY: number } | null>(null);
  const theme = useTheme();
  const markerId = `arrow-${useId().replace(/:/g, '')}`;
  const bounds = useMemo(() => ({
    minX: Math.min(0, ...nodes.map(node => node.x - 120)),
    minY: Math.min(0, ...nodes.map(node => node.y - 80)),
    maxX: Math.max(900, ...nodes.map(node => node.x + 240)),
    maxY: Math.max(520, ...nodes.map(node => node.y + 140))
  }), [nodes]);
  const byId = new Map(nodes.map(node => [node.id, node]));
  const baseWidth = bounds.maxX - bounds.minX;
  const baseHeight = bounds.maxY - bounds.minY;
  const viewWidth = baseWidth / zoom;
  const viewHeight = baseHeight / zoom;
  const viewX = bounds.minX + (baseWidth - viewWidth) / 2 + pan.x;
  const viewY = bounds.minY + (baseHeight - viewHeight) / 2 + pan.y;
  const updateZoom = (next: number) => {
    setZoom(Math.max(0.6, Math.min(1.8, next)));
    setPan({ x: 0, y: 0 });
  };
  const startPan = (event: ReactPointerEvent<SVGSVGElement>) => {
    if ((event.target as Element).closest('[data-graph-node]')) return;
    event.currentTarget.setPointerCapture(event.pointerId);
    dragOrigin.current = { x: event.clientX, y: event.clientY, panX: pan.x, panY: pan.y };
    setDragging(true);
  };
  const movePan = (event: ReactPointerEvent<SVGSVGElement>) => {
    if (!dragOrigin.current) return;
    const rect = event.currentTarget.getBoundingClientRect();
    setPan({
      x: dragOrigin.current.panX - (event.clientX - dragOrigin.current.x) * viewWidth / Math.max(1, rect.width),
      y: dragOrigin.current.panY - (event.clientY - dragOrigin.current.y) * viewHeight / Math.max(1, rect.height)
    });
  };
  const endPan = () => { dragOrigin.current = null; setDragging(false); };

  return (
    <Box sx={{ position: 'relative', width: '100%', overflow: 'hidden', border: 1, borderColor: 'divider', borderRadius: 2, bgcolor: 'background.default' }}>
      <Box sx={{ position: 'absolute', right: 12, top: 12, zIndex: 1, display: 'flex', gap: 1, bgcolor: 'background.paper', borderRadius: 1, p: 0.5 }}>
        <Tooltip title="Zoom out"><IconButton aria-label="Zoom out" onClick={() => updateZoom(zoom - 0.15)}><Box component="span" aria-hidden="true" sx={{ fontSize: 20, lineHeight: 1 }}>−</Box></IconButton></Tooltip>
        <Tooltip title="Zoom in"><IconButton aria-label="Zoom in" onClick={() => updateZoom(zoom + 0.15)}><Icon name="plus" /></IconButton></Tooltip>
        <Tooltip title="Reset zoom"><IconButton aria-label="Reset zoom" onClick={() => updateZoom(1)}><Icon name="overview" /></IconButton></Tooltip>
      </Box>
      <svg
        viewBox={`${viewX} ${viewY} ${viewWidth} ${viewHeight}`}
        width="100%"
        height={height}
        role="group"
        aria-label={ariaLabel}
        onPointerDown={startPan} onPointerMove={movePan} onPointerUp={endPan} onPointerCancel={endPan}
        onWheel={event => { event.preventDefault(); updateZoom(zoom + (event.deltaY < 0 ? 0.1 : -0.1)); }}
        style={{ display: 'block', touchAction: 'none', cursor: dragging ? 'grabbing' : 'grab' }}
      >
        <defs>
          <marker id={markerId} markerWidth="8" markerHeight="8" refX="7" refY="4" orient="auto"><path d="M0,0 L8,4 L0,8 Z" fill={theme.palette.text.disabled} /></marker>
        </defs>
        {edges.map(edge => {
          const source = byId.get(edge.source);
          const target = byId.get(edge.target);
          if (!source || !target) return null;
          const width = edge.kind === 'collaborates' ? Math.min(6, 1 + edge.weight * 0.6) : 1.5;
          return (
            <g key={edge.id}>
              <line x1={source.x + 90} y1={source.y + 42} x2={target.x + 90} y2={target.y + 42} stroke={theme.palette.text.disabled} strokeWidth={width} strokeDasharray={edge.kind === 'reports_to' ? '6 4' : undefined} markerEnd={`url(#${markerId})`} opacity={edge.kind === 'collaborates' ? 0.8 : 0.55} />
              {edge.kind === 'collaborates' && edge.weight > 1 ? <text x={(source.x + target.x) / 2 + 90} y={(source.y + target.y) / 2 + 34} textAnchor="middle" fontSize="12" fill={theme.palette.text.secondary}>{edge.weight}</text> : null}
            </g>
          );
        })}
        {nodes.map(node => {
          const selected = selectedId === node.id || focusedId === node.id;
          const fill = node.kind === 'Employee' ? theme.palette.primary.light : node.kind === 'Conversation' ? theme.palette.warning.light : theme.palette.success.light;
          const stroke = selected ? theme.palette.primary.main : theme.palette.text.disabled;
          return (
            <g
              key={node.id}
              data-graph-node
              role="button"
              tabIndex={0}
              aria-label={`${node.label}, ${node.subtitle}`}
              aria-pressed={selected}
              onClick={() => onSelect(node)}
              onFocus={() => setFocusedId(node.id)} onBlur={() => setFocusedId(null)}
              onKeyDown={event => { if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); onSelect(node); } }}
              style={{ cursor: 'pointer' }}
            >
              <rect x={node.x} y={node.y} width="180" height="84" rx="14" fill={fill} stroke={stroke} strokeWidth={selected ? 3 : 1.5} />
              <circle cx={node.x + 22} cy={node.y + 22} r="8" fill={node.status === 'Busy' ? theme.palette.warning.main : node.status === 'Blocked' ? theme.palette.error.main : theme.palette.success.main} />
              <text x={node.x + 38} y={node.y + 27} fontSize="14" fontWeight="500" fill={theme.palette.text.primary}>{node.label.slice(0, 22)}</text>
              <text x={node.x + 16} y={node.y + 52} fontSize="11" fill={theme.palette.text.secondary}>{node.subtitle.slice(0, 30)}</text>
              <text x={node.x + 16} y={node.y + 70} fontSize="10" fill={theme.palette.text.secondary}>{node.kind} · {node.status}</text>
            </g>
          );
        })}
      </svg>
    </Box>
  );
}
