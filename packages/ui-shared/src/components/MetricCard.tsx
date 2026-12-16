import type { ReactNode } from 'react';
import { Box, Stack } from '@mui/material';
import { Card, type CardTone } from './Card';
import { Icon, type IconName } from './Icon';
import { Text } from './Text';
import { designTokens } from '../theme/theme';

export interface MetricCardProps {
  label: string;
  value: ReactNode;
  hint?: ReactNode;
  icon?: IconName;
  tone?: CardTone;
  action?: ReactNode;
}

const toneColor: Record<CardTone, string> = {
  default: designTokens.color.primary,
  info: designTokens.color.info,
  success: designTokens.color.success,
  warning: designTokens.color.warning,
  error: designTokens.color.error
};

export function MetricCard({ label, value, hint, icon, tone = 'default', action }: MetricCardProps) {
  return (
    <Card tone={tone} padding="small" sx={{ height: '100%', borderRadius: 0, borderColor: 'divider', '&:hover': { bgcolor: 'action.hover' } }}>
      <Stack spacing={1.25} sx={{ minWidth: 0 }}>
        <Stack direction="row" spacing={1} alignItems="center" sx={{ justifyContent: 'space-between' }}>
          <Stack direction="row" spacing={1} alignItems="center" sx={{ minWidth: 0 }}>
            <Box aria-hidden="true" sx={{ width: 6, height: 6, borderRadius: '50%', flexShrink: 0, bgcolor: toneColor[tone] }} />
            <Text variant="overline" color="text.secondary" sx={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{label}</Text>
          </Stack>
          {action ?? (icon ? <Icon name={icon} sx={{ color: designTokens.color.textTertiary, fontSize: 17, flexShrink: 0 }} /> : null)}
        </Stack>
        <Text variant="metric" component="div">{value}</Text>
        {hint ? <Text variant="caption" color="text.secondary">{hint}</Text> : null}
      </Stack>
    </Card>
  );
}
