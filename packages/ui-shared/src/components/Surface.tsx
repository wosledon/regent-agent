import type { ElementType, HTMLAttributes, PropsWithChildren } from 'react';
import { Box, type SxProps, type Theme } from '@mui/material';

type Responsive<T> = T | { xs?: T; sm?: T; md?: T; lg?: T; xl?: T };

export interface SurfaceProps extends PropsWithChildren, Omit<HTMLAttributes<HTMLDivElement>, 'color'> {
  component?: ElementType;
  padding?: Responsive<number>;
  paddingX?: Responsive<number>;
  paddingY?: Responsive<number>;
  background?: 'canvas' | 'surface' | 'transparent';
  border?: 'none' | 'all' | 'top' | 'bottom' | 'left' | 'right' | 'top-bottom';
  borderTone?: 'default' | 'primary' | 'error';
  radius?: 'none' | 'small' | 'medium';
  overflow?: 'visible' | 'hidden' | 'auto';
  align?: 'start' | 'center' | 'between' | 'baseline';
  display?: Responsive<'block' | 'flex' | 'grid' | 'none'>;
  minHeight?: Responsive<number>;
  interactive?: boolean;
  centeredContent?: boolean;
}

export function Surface({ component = 'div', padding, paddingX, paddingY, background = 'transparent', border = 'none', borderTone = 'default', radius = 'none', overflow, align, display, minHeight, interactive = false, centeredContent = false, children, ...props }: SurfaceProps) {
  const bgcolor = background === 'surface' ? 'background.paper' : background === 'canvas' ? 'background.default' : 'transparent';
  const borderColor = borderTone === 'default' ? 'divider' : `${borderTone}.main`;
  const styles: SxProps<Theme> = {
    minWidth: 0,
    cursor: props.onClick ? 'pointer' : undefined,
    '&:focus-visible': props.onClick ? { outline: 2, outlineColor: 'primary.main', outlineOffset: 2 } : undefined,
    p: padding,
    px: paddingX,
    py: paddingY,
    bgcolor,
    display,
    minHeight,
    overflow,
    transition: interactive ? 'background-color 150ms ease' : undefined,
    '&:hover': interactive ? { bgcolor: 'action.hover' } : undefined,
    borderRadius: radius === 'small' ? 1 : radius === 'medium' ? 2 : 0,
    ...(border === 'all' ? { border: 1, borderColor } : {}),
    ...(border === 'top' ? { borderTop: 1, borderColor } : {}),
    ...(border === 'bottom' ? { borderBottom: 1, borderColor } : {}),
    ...(border === 'left' ? { borderLeft: 3, borderColor } : {}),
    ...(border === 'right' ? { borderRight: 1, borderColor } : {}),
    ...(border === 'top-bottom' ? { borderBlock: 1, borderColor } : {}),
    ...(align ? { display: 'flex', alignItems: align === 'baseline' ? 'baseline' : align === 'start' ? 'flex-start' : 'center', justifyContent: align === 'between' ? 'space-between' : undefined } : {}),
    ...(centeredContent ? { display: 'grid', placeItems: 'center', textAlign: 'center' } : {})
  };
  return <Box component={component} sx={styles} {...props}>{children}</Box>;
}
