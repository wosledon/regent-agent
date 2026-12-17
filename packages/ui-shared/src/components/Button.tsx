import type { ButtonHTMLAttributes, ReactNode } from 'react';
import { Button as MuiButton, CircularProgress, type SxProps, type Theme } from '@mui/material';

export type ButtonTone = 'primary' | 'secondary' | 'danger' | 'neutral';

export interface ButtonProps extends Omit<ButtonHTMLAttributes<HTMLButtonElement>, 'color'> {
  tone?: ButtonTone;
  loading?: boolean;
  startIcon?: ReactNode;
  size?: 'small' | 'medium' | 'large';
  fullWidth?: boolean;
  fullWidthOnMobile?: boolean;
  iconOnlyOnMobile?: boolean;
  align?: 'start' | 'center';
  multiline?: boolean;
  mobileOnly?: boolean;
  sx?: SxProps<Theme>;
}

export function Button({ tone = 'primary', loading, startIcon, size = 'medium', fullWidth = false, fullWidthOnMobile = false, iconOnlyOnMobile = false, align = 'center', multiline = false, mobileOnly = false, children, disabled, sx, ...props }: ButtonProps) {
  const color = tone === 'danger' ? 'error' : tone === 'secondary' ? 'primary' : tone === 'neutral' ? 'inherit' : 'primary';
  const variant = tone === 'neutral' ? 'text' : tone === 'secondary' ? 'outlined' : 'contained';
  return (
    <MuiButton
      color={color}
      variant={variant}
      size={size}
      startIcon={loading ? <CircularProgress size={16} color="inherit" aria-hidden="true" /> : startIcon}
      disabled={disabled || loading}
      aria-busy={loading || undefined}
      sx={[{
        display: mobileOnly ? { xs: 'inline-flex', md: 'none' } : undefined,
        minWidth: mobileOnly || iconOnlyOnMobile ? { xs: 40, sm: tone === 'neutral' ? 0 : 96 } : tone === 'neutral' ? 0 : 96,
        width: fullWidth ? '100%' : fullWidthOnMobile ? { xs: '100%', md: 'auto' } : undefined,
        px: iconOnlyOnMobile ? { xs: 1, sm: 1.75 } : multiline ? 1.25 : undefined,
        py: multiline ? 1.25 : undefined,
        height: multiline ? 'auto' : undefined,
        minHeight: multiline ? 64 : fullWidth ? 44 : fullWidthOnMobile ? { xs: 44, md: undefined } : undefined,
        justifyContent: align === 'start' ? 'flex-start' : undefined,
        textAlign: align === 'start' ? 'left' : undefined,
        '& .regent-button-label': iconOnlyOnMobile ? { display: { xs: 'none', sm: 'inline' } } : undefined
      }, ...(Array.isArray(sx) ? sx : sx ? [sx] : [])]}
      {...props}
    >
      <span className="regent-button-label" style={{ opacity: loading ? 0.72 : 1, minWidth: 0 }}>{children}</span>
    </MuiButton>
  );
}
