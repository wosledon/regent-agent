import { useId, type PropsWithChildren } from 'react';
import { Box, Paper, Stack } from '@mui/material';
import type { AppLocale } from '../locale';
import { designTokens } from '../theme/theme';
import { visuallyHidden } from '../utils/visuallyHidden';
import { Icon, type IconName } from './Icon';
import { LocaleSwitch } from './LocaleSwitch';
import { Text } from './Text';

export interface AuthHighlight {
  icon: IconName;
  title: string;
  description: string;
}

export interface AuthLayoutProps extends PropsWithChildren {
  audience: string;
  headline: string;
  description: string;
  highlights: ReadonlyArray<AuthHighlight>;
  footer: string;
  locale: AppLocale;
  onLocaleChange: (locale: AppLocale) => void;
  localeLabel: string;
}

export function AuthLayout({ audience, headline, description, highlights, footer, locale,
  onLocaleChange, localeLabel, children }: AuthLayoutProps) {
  const marketingTitleId = useId();
  return (
    <Box sx={{
      minHeight: '100vh',
      display: 'grid',
      gridTemplateColumns: { xs: '1fr', md: 'minmax(0, 1.12fr) minmax(440px, 0.88fr)' },
      bgcolor: 'background.default'
    }}>
      <Box component="aside" aria-labelledby={marketingTitleId} data-testid="auth-marketing" sx={{
        display: { xs: 'none', md: 'flex' },
        flexDirection: 'column',
        justifyContent: 'space-between',
        position: 'relative',
        overflow: 'hidden',
        p: { md: 5, lg: 6 },
        color: designTokens.color.navText,
        bgcolor: designTokens.color.navBackground,
        '&::before': {
          content: '""',
          position: 'absolute',
          inset: 0,
          opacity: 0.55,
          backgroundImage: `linear-gradient(${designTokens.color.navBorder} 1px, transparent 1px), linear-gradient(90deg, ${designTokens.color.navBorder} 1px, transparent 1px)`,
          backgroundSize: '56px 56px',
          maskImage: 'linear-gradient(to bottom right, black, transparent 78%)'
        },
        '&::after': {
          content: '""',
          position: 'absolute',
          width: 420,
          height: 420,
          right: -180,
          bottom: -190,
          borderRadius: '50%',
          border: `1px solid ${designTokens.color.navIndicator}`,
          opacity: 0.35
        }
      }}>
        <Box component="h1" sx={visuallyHidden}>{headline}</Box>
        <Stack spacing={4} sx={{ position: 'relative', zIndex: 1, maxWidth: 640, width: '100%' }}>
          <Stack direction="row" spacing={1.5} alignItems="center">
            <Box sx={{ width: 38, height: 38, borderRadius: designTokens.radius.sm, display: 'grid', placeItems: 'center', bgcolor: designTokens.color.navIndicator, color: designTokens.color.navBackground }}>
              <Icon name="agent" sx={{ color: 'inherit', fontSize: 21 }} />
            </Box>
            <Text component="span" sx={{ color: 'common.white', fontSize: '1rem', fontWeight: 700, letterSpacing: '-0.02em' }}>Regent Agent</Text>
          </Stack>
          <Stack spacing={2.5}>
            <Text variant="overline" sx={{ color: designTokens.color.navIndicator }}>{audience}</Text>
            <Text id={marketingTitleId} variant="display" component="h2" sx={{ color: 'common.white', maxWidth: '11ch', fontSize: { md: '3.25rem', lg: '4rem' } }}>{headline}</Text>
            <Text sx={{ fontSize: '1rem', lineHeight: 1.6, color: designTokens.color.navTextMuted, maxWidth: '52ch' }}>{description}</Text>
          </Stack>
          <Stack spacing={0} sx={{ maxWidth: 600 }}>
            {highlights.map((item, index) => (
              <Stack key={item.title} direction="row" spacing={2} alignItems="flex-start" sx={{ py: 1.75, borderTop: `1px solid ${designTokens.color.navBorder}` }}>
                <Text variant="mono" sx={{ color: designTokens.color.navIndicator, minWidth: 22, pt: 0.25 }}>{String(index + 1).padStart(2, '0')}</Text>
                <Stack spacing={0.5}>
                  <Text sx={{ fontWeight: 600, color: 'common.white', fontSize: '.9375rem' }}>{item.title}</Text>
                  <Text variant="secondary" sx={{ color: designTokens.color.navTextMuted }}>{item.description}</Text>
                </Stack>
              </Stack>
            ))}
          </Stack>
        </Stack>
      </Box>

      <Box sx={{ display: 'flex', flexDirection: 'column', minWidth: 0, minHeight: '100vh', px: { xs: 2, sm: 4 }, py: { xs: 2, sm: 2.5 } }}>
        <Box component="header">
          <Stack direction="row" alignItems="center" spacing={2} sx={{ justifyContent: 'space-between', flexWrap: 'wrap', minHeight: 40 }}>
            <Box data-testid="auth-mobile-brand" sx={{ display: { md: 'none' } }}>
              <Stack direction="row" spacing={1} alignItems="center">
                <Box sx={{ width: 30, height: 30, borderRadius: designTokens.radius.sm, display: 'grid', placeItems: 'center', bgcolor: designTokens.color.navBackground, color: designTokens.color.navIndicator }}>
                  <Icon name="agent" sx={{ color: 'inherit', fontSize: 18 }} />
                </Box>
                <Text component="span" sx={{ fontWeight: 700, letterSpacing: '-0.02em' }}>Regent Agent</Text>
              </Stack>
            </Box>
            <Box sx={{ ml: 'auto' }}><LocaleSwitch value={locale} onChange={onLocaleChange} label={localeLabel} /></Box>
          </Stack>
        </Box>
        <Box component="main" sx={{ flex: 1, display: 'grid', placeItems: 'center', py: { xs: 3, md: 4 } }}>
          <Paper elevation={0} variant="outlined" sx={{
            width: '100%',
            maxWidth: 460,
            p: { xs: 3, sm: 4 },
            borderRadius: designTokens.radius.sm,
            bgcolor: 'background.paper',
            borderColor: designTokens.color.borderSubtle,
            boxShadow: '0 18px 45px rgba(26,23,20,.05)'
          }}>
            {children}
          </Paper>
        </Box>
        <Text component="footer" variant="caption" color="text.secondary" align="center">{footer}</Text>
      </Box>
    </Box>
  );
}
