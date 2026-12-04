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

const iconTone: Record<CardTone, { background: string; color: string }> = {
  default: { background: designTokens.color.primarySoft, color: designTokens.color.primary },
  info: { background: designTokens.color.infoSoft, color: designTokens.color.info },
  success: { background: designTokens.color.successSoft, color: designTokens.color.success },
  warning: { background: designTokens.color.warningSoft, color: designTokens.color.warning },
  error: { background: designTokens.color.errorSoft, color: designTokens.color.error }
};

export function MetricCard({ label, value, hint, icon, tone = 'default', action }: MetricCardProps) {
  const iconStyle = iconTone[tone];
  return (
    <Card tone={tone} padding="small" sx={{ height: '100%' }}>
      <Stack direction="row" spacing={1.5} alignItems="flex-start" justifyContent="space-between">
        <Stack spacing={0.5} sx={{ minWidth: 0 }}>
          <Text variant="caption" color="text.secondary">{label}</Text>
          <Text variant="metric" component="div">{value}</Text>
          {hint ? <Text variant="secondary">{hint}</Text> : null}
        </Stack>
        {action ?? (icon ? (
          <Box
            aria-hidden="true"
            sx={{
              width: 40,
              height: 40,
              borderRadius: `${designTokens.radius.md}px`,
              display: 'grid',
              placeItems: 'center',
              bgcolor: iconStyle.background,
              color: iconStyle.color,
              flexShrink: 0
            }}
          >
            <Icon name={icon} sx={{ fontSize: 20 }} />
          </Box>
        ) : null)}
      </Stack>
    </Card>
  );
}