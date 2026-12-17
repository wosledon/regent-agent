import type { PropsWithChildren } from 'react';
import { Box } from '@mui/material';
import { designTokens } from '../theme/theme';

export interface ScrollRegionProps extends PropsWithChildren {
  maxHeight: number;
  label?: string;
}

export function ScrollRegion({ maxHeight, label, children }: ScrollRegionProps) {
  return <Box aria-label={label} sx={{ maxHeight, overflowY: 'auto', overscrollBehavior: 'contain', minWidth: 0 }}>{children}</Box>;
}

export interface ProgressBarProps {
  label: string;
  value: number;
  maximum?: number;
  tone?: 'primary' | 'success' | 'warning' | 'error';
}

export function ProgressBar({ label, value, maximum = 100, tone = 'primary' }: ProgressBarProps) {
  const percentage = maximum > 0 ? Math.max(0, Math.min(100, value / maximum * 100)) : 0;
  return <Box role="progressbar" aria-label={label} aria-valuenow={value} aria-valuemin={0} aria-valuemax={maximum} sx={{ height: 4, bgcolor: 'action.hover', overflow: 'hidden', borderRadius: designTokens.radius.pill }}><Box sx={{ width: `${percentage}%`, height: '100%', bgcolor: `${tone}.main` }} /></Box>;
}

export interface StatusDotProps {
  tone?: 'primary' | 'success' | 'warning' | 'error' | 'info' | 'neutral';
  shape?: 'circle' | 'square' | 'line' | 'dashed-line';
  glow?: boolean;
}

export function StatusDot({ tone = 'primary', shape = 'circle', glow = false }: StatusDotProps) {
  const line = shape === 'line' || shape === 'dashed-line';
  const color = tone === 'neutral' ? designTokens.color.textTertiary : designTokens.color[tone];
  return <Box component="span" aria-hidden="true" sx={line ? { width: 18, flexShrink: 0, borderTop: `2px ${shape === 'dashed-line' ? 'dashed' : 'solid'} ${color}` } : { width: shape === 'square' ? 10 : 7, height: shape === 'square' ? 10 : 7, flexShrink: 0, borderRadius: shape === 'square' ? '2px' : '50%', bgcolor: color, boxShadow: glow ? `0 0 16px ${color}` : undefined }} />;
}
