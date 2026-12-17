import type { PropsWithChildren, ReactNode } from 'react';
import { Box } from '@mui/material';
import { Stack } from './Layout';

export interface CanvasSurfaceProps extends PropsWithChildren {
  label: string;
  descriptionId?: string;
  toolbar?: ReactNode;
  legend?: ReactNode;
  footer?: ReactNode;
  height?: number;
}

export function CanvasSurface({ label, descriptionId, toolbar, legend, footer, height, children }: CanvasSurfaceProps) {
  return <Box role="group" aria-label={label} aria-describedby={descriptionId} sx={{ position: 'relative', width: '100%', minWidth: 0, overflow: 'hidden', border: 1, borderColor: 'divider', borderRadius: 2, bgcolor: 'background.default' }}>
    {legend ? <Box id={descriptionId} sx={{ borderBottom: 1, borderColor: 'divider', bgcolor: 'background.paper' }}>{legend}</Box> : null}
    <Box sx={{ position: 'relative', width: '100%', minHeight: height, overflow: 'auto' }}>
      {toolbar ? <Stack direction="row" spacing={0.5} alignItems="center" sx={{ position: 'absolute', right: 12, top: 12, zIndex: 1, bgcolor: 'background.paper', border: 1, borderColor: 'divider', borderRadius: 1, px: 0.5, py: 0.25 }}>{toolbar}</Stack> : null}
      {children}
    </Box>
    {footer ? <Box sx={{ minHeight: 58, px: 2, py: 1.5, borderTop: 1, borderColor: 'divider' }} aria-live="polite">{footer}</Box> : null}
  </Box>;
}
