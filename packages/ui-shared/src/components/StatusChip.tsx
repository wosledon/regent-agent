import CircleIcon from '@mui/icons-material/Circle';
import type { ChipProps } from '@mui/material';
import { Chip as MuiChip } from '@mui/material';
import { designTokens } from '../theme/theme';

export type ChipTone = 'neutral' | 'success' | 'warning' | 'error' | 'info';

export interface StatusChipProps extends Omit<ChipProps, 'color'> {
  tone?: ChipTone;
  soft?: boolean;
  alignStart?: boolean;
}

const toneStyles: Record<ChipTone, { color: string; background: string; border: string }> = {
  neutral: { color: designTokens.color.textSecondary, background: designTokens.color.surfaceHover, border: designTokens.color.borderSubtle },
  success: { color: designTokens.color.success, background: designTokens.color.successSoft, border: designTokens.color.borderDefault },
  warning: { color: designTokens.color.warning, background: designTokens.color.warningSoft, border: designTokens.color.borderDefault },
  error: { color: designTokens.color.error, background: designTokens.color.errorSoft, border: designTokens.color.borderDefault },
  info: { color: designTokens.color.info, background: designTokens.color.infoSoft, border: designTokens.color.borderDefault }
};

export function StatusChip({ tone = 'neutral', soft = true, alignStart = false, icon, sx, ...props }: StatusChipProps) {
  const style = toneStyles[tone];
  return (
    <MuiChip
      size="small"
      variant="outlined"
      icon={icon ?? <CircleIcon sx={{ fontSize: 7 }} />}
      sx={[{
        height: 24,
        alignSelf: alignStart ? 'flex-start' : undefined,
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
