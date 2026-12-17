import type { PropsWithChildren, ReactNode } from 'react';
import { Card as MuiCard, CardContent, Divider, Stack, type SxProps, type Theme } from '@mui/material';
import { Text } from './Text';
import { designTokens } from '../theme/theme';

export type CardTone = 'default' | 'info' | 'success' | 'warning' | 'error';

export interface CardProps extends PropsWithChildren {
  title?: string;
  description?: string;
  action?: ReactNode;
  footer?: ReactNode;
  tone?: CardTone;
  padding?: 'none' | 'small' | 'normal';
  headingLevel?: 'h2' | 'h3' | 'div';
  fill?: boolean;
  clipped?: boolean;
  quiet?: boolean;
  maxWidth?: number;
  centered?: boolean;
  sticky?: boolean;
  sx?: SxProps<Theme>;
}

const railColor: Record<CardTone, string> = {
  default: 'transparent',
  info: designTokens.color.info,
  success: designTokens.color.success,
  warning: designTokens.color.warning,
  error: designTokens.color.error
};

export function Card({ title, description, action, footer, tone = 'default', padding = 'normal', headingLevel = 'h2', fill = false, clipped = false, quiet = false, maxWidth, centered = false, sticky = false, sx, children }: CardProps) {
  return (
    <MuiCard style={{ borderLeft: tone === 'default' ? undefined : `2px solid ${railColor[tone]}` }} sx={[{ minWidth: 0, maxWidth, mx: centered ? 'auto' : undefined, width: centered ? '100%' : undefined, position: sticky ? { lg: 'sticky' } : undefined, top: sticky ? 80 : undefined, height: fill ? '100%' : undefined, overflow: clipped ? 'hidden' : undefined, borderColor: quiet ? 'divider' : undefined, transition: `border-color ${designTokens.motion.fast} ${designTokens.motion.easing}, box-shadow ${designTokens.motion.fast} ${designTokens.motion.easing}`, '&:hover': { borderColor: designTokens.color.borderDefault } }, ...(Array.isArray(sx) ? sx : sx ? [sx] : [])]}>
      {title || description || action ? (
        <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5} sx={{ px: padding === 'none' ? 0 : { xs: 2, sm: 2.5 }, pt: padding === 'none' ? 0 : { xs: 2, sm: 2.25 }, pb: title || description ? 1.25 : padding === 'none' ? 0 : 2.25, alignItems: { xs: 'stretch', sm: 'flex-start' }, justifyContent: 'space-between' }}>
          <Stack spacing={0.25} sx={{ minWidth: 0 }}>
            {title ? <Text variant="cardTitle" component={headingLevel}>{title}</Text> : null}
            {description ? <Text variant="secondary">{description}</Text> : null}
          </Stack>
          {action ? <Stack direction="row" spacing={0.5} sx={{ flexShrink: 0, flexWrap: 'wrap' }}>{action}</Stack> : null}
        </Stack>
      ) : null}
      <CardContent sx={{ p: padding === 'none' ? 0 : padding === 'small' ? { xs: 1.75, sm: 2 } : { xs: 2, sm: 2.25 }, '&:last-child': { pb: padding === 'none' ? 0 : footer ? 1.5 : { xs: 2, sm: 2.25 } } }}>
        <Stack spacing={2}>{children}</Stack>
      </CardContent>
      {footer ? <><Divider /><Stack sx={{ px: padding === 'none' ? 0 : { xs: 2, sm: 2.5 }, py: 1.5 }}>{footer}</Stack></> : null}
    </MuiCard>
  );
}
