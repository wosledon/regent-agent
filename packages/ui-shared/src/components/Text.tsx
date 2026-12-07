import { Typography, type TypographyProps } from '@mui/material';
import { designTokens } from '../theme/theme';

export type TextVariant =
  | 'display'
  | 'h1'
  | 'h2'
  | 'h3'
  | 'section'
  | 'cardTitle'
  | 'body'
  | 'bodyStrong'
  | 'secondary'
  | 'caption'
  | 'label'
  | 'overline'
  | 'metric'
  | 'mono';

export interface TextProps extends Omit<TypographyProps, 'variant'> {
  variant?: TextVariant;
  htmlFor?: string;
}

const variantMap: Record<TextVariant, TypographyProps['variant']> = {
  display: 'h1',
  h1: 'h1',
  h2: 'h2',
  h3: 'h3',
  section: 'h2',
  cardTitle: 'h3',
  body: 'body1',
  bodyStrong: 'body1',
  secondary: 'body2',
  caption: 'caption',
  label: 'subtitle2',
  overline: 'overline',
  metric: 'h2',
  mono: 'caption'
};

export function Text({ variant = 'body', children, sx, ...props }: TextProps) {
  const mapped = variantMap[variant];
  const variantStyles = variant === 'display'
    ? { fontFamily: designTokens.font.display, fontSize: { xs: '2.5rem', md: '4rem' }, lineHeight: { xs: 1.04, md: 0.98 }, letterSpacing: '-0.045em', fontWeight: 600 }
    : variant === 'metric'
      ? { fontFamily: designTokens.font.sans, fontSize: '1.875rem', lineHeight: 1.05, fontWeight: 600, letterSpacing: '-0.035em', fontVariantNumeric: 'tabular-nums' }
      : variant === 'bodyStrong'
        ? { fontWeight: 600 }
        : variant === 'secondary'
          ? { color: 'text.secondary' }
          : variant === 'mono'
            ? { fontFamily: designTokens.font.mono, fontSize: '.75rem', fontVariantNumeric: 'tabular-nums' }
            : variant === 'label'
              ? { fontWeight: 600 }
              : {};
  return <Typography variant={mapped} component={variant === 'label' ? 'span' : undefined} sx={[variantStyles, ...(Array.isArray(sx) ? sx : sx ? [sx] : [])]} {...props}>{children}</Typography>;
}
