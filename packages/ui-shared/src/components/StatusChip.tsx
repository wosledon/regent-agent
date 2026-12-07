import CircleIcon from '@mui/icons-material/Circle';
import type { ChipProps } from '@mui/material';
import { Chip as MuiChip } from '@mui/material';
import { designTokens } from '../theme/theme';

export type ChipTone = 'neutral' | 'success' | 'warning' | 'error' | 'info';

export interface StatusChipProps extends Omit<ChipProps, 'color'> {
  tone?: ChipTone;
  soft?: boolean;
}

const toneStyles: Record<ChipTone, { color: string; background: string; border: string }> = {
  neutral: { color: designTokens.color.textSecondary, background: designTokens.color.surfaceHover, border: designTokens.color.borderSubtle },
  success: { color: designTokens.color.success, background: designTokens.color.successSoft, border: '#C4D9CE' },
  warning: { color: designTokens.color.warning, background: designTokens.color.warningSoft, border: '#E3CE9E' },
  error: { color: designTokens.color.error, background: designTokens.color.errorSoft, border: '#E7C1BA' },
  info: { color: designTokens.color.info, background: designTokens.color.infoSoft, border: '#C3D4E2' }
};

export function StatusChip({ tone = 'neutral', soft = true, icon, sx, ...props }: StatusChipProps) {
  const style = toneStyles[tone];
  return (
    <MuiChip
      size="small"
      variant="outlined"
      icon={icon ?? <CircleIcon sx={{ fontSize: 7 }} />}
      sx={[{
        height: 24,
        borderRadius: designTokens.radius.pill,
        fontSize: '.75rem',
        fontWeight: 600,
        color: style.color,
        backgroundColor: soft ? style.background : 'transparent',
        borderColor: style.border,
        '& .MuiChip-icon': { color: style.color, marginLeft: '8px', marginRight: '-2px' },
        '& .MuiChip-label': { px: 1 }
      }, ...(Array.isArray(sx) ? sx : sx ? [sx] : [])]}
      {...props}
    />
  );
}
