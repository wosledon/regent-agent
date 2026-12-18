import { createTheme, type ThemeOptions } from '@mui/material/styles';

export const designTokens = {
  color: {
    primary: '#82E6B5',
    primaryHover: '#A4EFC9',
    primarySoft: '#18392C',
    accent: '#79BDEA',
    accentText: '#B7DDF5',
    accentSoft: '#172F3E',
    success: '#82E6B5',
    successSoft: '#18392C',
    warning: '#E8BC74',
    warningSoft: '#392D19',
    error: '#F09388',
    errorSoft: '#3C2220',
    info: '#79BDEA',
    infoSoft: '#172F3E',
    background: '#0A0F0D',
    canvas: '#0D1311',
    surface: '#121A17',
    surfaceHover: '#1A2521',
    surfaceSelected: '#18392C',
    textPrimary: '#EDF4F0',
    textSecondary: '#A3B4AB',
    textTertiary: '#809188',
    textDisabled: '#64766C',
    borderSubtle: '#223029',
    borderDefault: '#35483E',
    borderStrong: '#4D6458',
    borderControl: '#536B5E',
    borderControlHover: '#82998C',
    focusLight: '#82E6B5',
    focusDark: '#82E6B5',
    navBackground: '#080D0B',
    navSurface: '#121B17',
    navText: '#EDF4F0',
    navTextMuted: '#91A399',
    navBorder: '#1F2C25',
    navActive: '#182B22',
    navIndicator: '#82E6B5'
  },
  font: {
    sans: '"Funnel Sans", "Segoe UI Variable Text", "Segoe UI", "Helvetica Neue", Arial, "Noto Sans", "PingFang SC", "Microsoft YaHei", sans-serif',
    display: '"Funnel Display", "Segoe UI Variable Display", "Segoe UI", "Helvetica Neue", Arial, "Noto Sans", "PingFang SC", "Microsoft YaHei", sans-serif',
    mono: '"DM Mono", "SFMono-Regular", Consolas, "Liberation Mono", monospace'
  },
  radius: { xs: '3px', sm: '6px', md: '10px', lg: '16px', pill: '999px' },
  spacing: { xxs: 2, xs: 4, sm: 8, md: 12, lg: 16, xl: 20, xxl: 24, xxxl: 32 },
  layout: {
    sidebarWidth: 224,
    topbarHeight: 64,
    contentMaxWidth: 1360,
    wideContentMaxWidth: 1680,
    readingMaxWidth: 880
  },
  motion: {
    fast: '120ms',
    normal: '180ms',
    slow: '260ms',
    easing: 'cubic-bezier(.22,1,.36,1)'
  }
} as const;

export type AppKind = 'tenant' | 'ops';

export const semanticShadows = {
  none: 'none',
  menu: '0 14px 36px rgba(26,23,20,.14)',
  dialog: '0 24px 64px rgba(26,23,20,.20)',
  drawer: '0 16px 40px rgba(26,23,20,.18)'
} as const;

const shadows: NonNullable<ThemeOptions['shadows']> = [
  semanticShadows.none,
  semanticShadows.menu,
  semanticShadows.dialog,
  semanticShadows.drawer,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog,
  semanticShadows.dialog
];

const coarseMobileTarget = '@media (pointer: coarse) and (max-width: 599px)';
const focusVisibleRing = {
  '&.Mui-focusVisible, &:focus-visible': {
    outline: `2px solid ${designTokens.color.focusLight}`,
    outlineOffset: 2
  }
};

export function createAppTheme(appKind: AppKind = 'tenant') {
  const controlHeight = appKind === 'ops' ? 38 : 40;
  const options: ThemeOptions = {
    palette: {
      mode: 'light',
      primary: { main: designTokens.color.primary, dark: designTokens.color.primaryHover, light: designTokens.color.primarySoft, contrastText: designTokens.color.navBackground },
      secondary: { main: designTokens.color.accent, dark: designTokens.color.accentText, light: designTokens.color.accentSoft, contrastText: designTokens.color.navBackground },
      success: { main: designTokens.color.success, light: designTokens.color.successSoft, contrastText: designTokens.color.navBackground },
      warning: { main: designTokens.color.warning, light: designTokens.color.warningSoft, contrastText: designTokens.color.navBackground },
      error: { main: designTokens.color.error, light: designTokens.color.errorSoft, contrastText: designTokens.color.navBackground },
      info: { main: designTokens.color.info, light: designTokens.color.infoSoft, contrastText: designTokens.color.navBackground },
      background: { default: designTokens.color.background, paper: designTokens.color.surface },
      text: { primary: designTokens.color.textPrimary, secondary: designTokens.color.textSecondary, disabled: designTokens.color.textDisabled },
      divider: designTokens.color.borderSubtle,
      action: {
        hover: designTokens.color.surfaceHover,
        selected: designTokens.color.surfaceSelected,
        disabled: designTokens.color.textDisabled,
        disabledBackground: designTokens.color.surfaceHover,
        focus: 'rgba(15,82,87,.16)'
      }
    },
    shape: { borderRadius: 10 },
    shadows,
    typography: {
      fontFamily: designTokens.font.sans,
      fontSize: 14,
      fontWeightLight: 400,
      fontWeightRegular: 400,
      fontWeightMedium: 500,
      fontWeightBold: 600,
      h1: { fontFamily: designTokens.font.display, fontSize: 'clamp(2rem, 1.6rem + 1.2vw, 2.75rem)', lineHeight: 1.02, fontWeight: 500, letterSpacing: '-0.035em', overflowWrap: 'anywhere' },
      h2: { fontFamily: designTokens.font.display, fontSize: '1.375rem', lineHeight: 1.2, fontWeight: 500, letterSpacing: '-0.03em', overflowWrap: 'anywhere' },
      h3: { fontSize: '1rem', lineHeight: '1.4rem', fontWeight: 600, letterSpacing: '-0.012em', overflowWrap: 'anywhere' },
      h4: { fontSize: '.9375rem', lineHeight: '1.375rem', fontWeight: 600, overflowWrap: 'anywhere' },
      h5: { fontSize: '.875rem', lineHeight: '1.25rem', fontWeight: 600, overflowWrap: 'anywhere' },
      h6: { fontSize: '.8125rem', lineHeight: '1.125rem', fontWeight: 600, letterSpacing: '0', textTransform: 'none', overflowWrap: 'anywhere' },
      subtitle1: { fontSize: '.875rem', lineHeight: '1.5rem', fontWeight: 400 },
      subtitle2: { fontSize: '.8125rem', lineHeight: '1.25rem', fontWeight: 600 },
      body1: { fontSize: '.9375rem', lineHeight: '1.5rem' },
      body2: { fontSize: '.8125rem', lineHeight: '1.375rem' },
      button: { fontSize: '.8125rem', lineHeight: '1.25rem', fontWeight: 600, textTransform: 'none' },
      caption: { fontSize: '.75rem', lineHeight: '1.125rem', fontWeight: 500 },
      overline: { fontSize: '.6875rem', lineHeight: '.875rem', fontWeight: 600, letterSpacing: '.06em', textTransform: 'none' }
    },
    components: {
      MuiCssBaseline: {
        styleOverrides: {
          ':root': { colorScheme: 'dark' },
          body: {
            backgroundColor: designTokens.color.background,
            color: designTokens.color.textPrimary,
            textRendering: 'optimizeLegibility',
            WebkitFontSmoothing: 'antialiased',
            MozOsxFontSmoothing: 'grayscale'
          },
          '#root': { minHeight: '100vh' },
          '*': { scrollbarWidth: 'thin', scrollbarColor: `${designTokens.color.borderDefault} transparent` },
          '::selection': { backgroundColor: designTokens.color.primarySoft, color: designTokens.color.textPrimary },
          '@media (prefers-reduced-motion: reduce)': {
            '*, *::before, *::after': { animationDuration: '0ms !important', transitionDuration: '0ms !important', scrollBehavior: 'auto !important' }
          }
        }
      },
      MuiButtonBase: {
        styleOverrides: {
          root: {
            ...focusVisibleRing,
            [coarseMobileTarget]: { minWidth: 44, minHeight: 44 }
          }
        }
      },
      MuiAppBar: {
        defaultProps: { elevation: 0, color: 'inherit' },
        styleOverrides: { root: { backgroundColor: designTokens.color.canvas, color: designTokens.color.textPrimary, borderBottom: `1px solid ${designTokens.color.borderSubtle}`, boxShadow: 'none' } }
      },
      MuiToolbar: {
        styleOverrides: { root: { minHeight: `${designTokens.layout.topbarHeight}px !important`, minWidth: 0 } }
      },
      MuiButton: {
        defaultProps: { disableElevation: true },
        styleOverrides: {
          root: { ...focusVisibleRing, minHeight: controlHeight, padding: '8px 16px', borderRadius: designTokens.radius.sm, fontSize: '.8125rem', fontWeight: 600, boxShadow: 'none', transition: `background-color ${designTokens.motion.fast} ${designTokens.motion.easing}, border-color ${designTokens.motion.fast} ${designTokens.motion.easing}, color ${designTokens.motion.fast} ${designTokens.motion.easing}, transform ${designTokens.motion.fast} ${designTokens.motion.easing}`, '&:hover': { transform: 'translateY(-1px)' }, '&:active': { transform: 'translateY(1px) scale(.985)' }, '&.Mui-disabled': { transform: 'none' }, [coarseMobileTarget]: { minWidth: 44, minHeight: 44 } },
          contained: { boxShadow: 'none', color: designTokens.color.navBackground, '&:hover': { boxShadow: 'none', backgroundColor: designTokens.color.primaryHover, color: designTokens.color.navBackground } },
          outlined: { borderColor: designTokens.color.borderControl, backgroundColor: designTokens.color.surface, '&:hover': { borderColor: designTokens.color.borderControlHover, backgroundColor: designTokens.color.surfaceHover } },
          text: { padding: '7px 10px', color: designTokens.color.textSecondary, '&:hover': { backgroundColor: designTokens.color.surfaceHover, color: designTokens.color.textPrimary } }
        }
      },
      MuiIconButton: {
        styleOverrides: { root: { ...focusVisibleRing, borderRadius: designTokens.radius.sm, width: 36, height: 36, color: designTokens.color.textSecondary, '&:hover': { backgroundColor: designTokens.color.surfaceHover, color: designTokens.color.textPrimary }, [coarseMobileTarget]: { minWidth: 44, minHeight: 44 } } }
      },
      MuiCard: {
        defaultProps: { variant: 'outlined' },
        styleOverrides: { root: { borderRadius: designTokens.radius.lg, borderColor: designTokens.color.borderSubtle, backgroundColor: designTokens.color.surface, backgroundImage: 'none', boxShadow: 'none' } }
      },
      MuiPaper: {
        styleOverrides: { root: { backgroundImage: 'none' }, outlined: { borderColor: designTokens.color.borderSubtle } }
      },
      MuiMenu: {
        styleOverrides: { paper: { boxShadow: semanticShadows.menu, border: `1px solid ${designTokens.color.borderSubtle}`, backgroundColor: designTokens.color.surface, color: designTokens.color.textPrimary } }
      },
      MuiMenuItem: {
        styleOverrides: { root: { minHeight: 40, color: designTokens.color.textPrimary, [coarseMobileTarget]: { minHeight: 44 } } }
      },
      MuiPopover: {
        styleOverrides: { paper: { boxShadow: semanticShadows.menu, border: `1px solid ${designTokens.color.borderSubtle}`, backgroundColor: designTokens.color.surface, color: designTokens.color.textPrimary } }
      },
      MuiAutocomplete: {
        styleOverrides: {
          paper: { backgroundColor: designTokens.color.surface, color: designTokens.color.textPrimary },
          listbox: { padding: 4, maxHeight: 320, '& .MuiAutocomplete-option': { minHeight: 40, borderRadius: designTokens.radius.sm, [coarseMobileTarget]: { minHeight: 44 } } },
          noOptions: { color: designTokens.color.textSecondary }
        }
      },
      MuiOutlinedInput: {
        styleOverrides: {
          root: { minHeight: controlHeight, borderRadius: designTokens.radius.sm, backgroundColor: designTokens.color.surface, fontSize: '.875rem', '&:hover .MuiOutlinedInput-notchedOutline': { borderColor: designTokens.color.borderControlHover }, '&.Mui-focused .MuiOutlinedInput-notchedOutline': { borderColor: designTokens.color.primary, borderWidth: 2 }, '&.Mui-error .MuiOutlinedInput-notchedOutline': { borderColor: designTokens.color.error }, [coarseMobileTarget]: { minWidth: 44, minHeight: 44 } },
          notchedOutline: { borderColor: designTokens.color.borderControl },
          input: { padding: '8px 12px', '&::placeholder': { color: designTokens.color.textTertiary, opacity: 1 } }
        }
      },
      MuiInputBase: {
        styleOverrides: {
          root: { color: designTokens.color.textPrimary, caretColor: designTokens.color.primary, [coarseMobileTarget]: { minWidth: 44, minHeight: 44 } },
          input: { color: designTokens.color.textPrimary, '&.Mui-disabled': { color: designTokens.color.textDisabled, WebkitTextFillColor: designTokens.color.textDisabled } }
        }
      },
      MuiInputAdornment: {
        styleOverrides: { root: { color: designTokens.color.textTertiary } }
      },
      MuiInputLabel: {
        styleOverrides: { root: { fontSize: '.8125rem', fontWeight: 500, color: designTokens.color.textSecondary, '&.Mui-focused': { color: designTokens.color.primary } } }
      },
      MuiFormHelperText: {
        styleOverrides: { root: { fontSize: '.75rem', lineHeight: 1.3, marginLeft: 0, color: designTokens.color.textTertiary } }
      },
      MuiSelect: {
        defaultProps: { size: 'small' },
        styleOverrides: {
          root: { borderRadius: designTokens.radius.sm, color: designTokens.color.textPrimary, [coarseMobileTarget]: { minWidth: 44, minHeight: 44 } },
          icon: { color: designTokens.color.textSecondary },
          select: { color: designTokens.color.textPrimary, '&.Mui-disabled': { color: designTokens.color.textDisabled, WebkitTextFillColor: designTokens.color.textDisabled } }
        }
      },
      MuiTableCell: {
        styleOverrides: {
          root: { fontSize: '.875rem', lineHeight: 1.35, padding: '11px 14px', borderBottomColor: designTokens.color.borderSubtle, color: designTokens.color.textPrimary, fontVariantNumeric: 'tabular-nums' },
          head: { fontSize: '.75rem', lineHeight: 1.1, fontWeight: 600, color: designTokens.color.textSecondary, backgroundColor: designTokens.color.canvas, height: 42, whiteSpace: 'nowrap' },
          sizeSmall: { padding: '9px 14px' },
          stickyHeader: { backgroundColor: designTokens.color.canvas, zIndex: 2 }
        }
      },
      MuiTableRow: {
        styleOverrides: { root: { '&:last-of-type td': { borderBottom: 0 }, '&.MuiTableRow-hover:hover': { backgroundColor: designTokens.color.surfaceHover } }, head: { '&:hover': { backgroundColor: designTokens.color.canvas } } }
      },
      MuiChip: {
        styleOverrides: { root: { borderRadius: designTokens.radius.pill, fontSize: '.75rem', lineHeight: 1, fontWeight: 600, height: 24 }, outlined: { borderColor: designTokens.color.borderDefault }, filled: { boxShadow: 'none' } }
      },
      MuiAlert: {
        styleOverrides: { root: { borderRadius: designTokens.radius.md, fontSize: '.875rem', lineHeight: 1.5, border: '1px solid' }, standardError: { backgroundColor: designTokens.color.errorSoft, borderColor: designTokens.color.error, color: designTokens.color.textPrimary }, standardWarning: { backgroundColor: designTokens.color.warningSoft, borderColor: designTokens.color.warning, color: designTokens.color.textPrimary }, standardSuccess: { backgroundColor: designTokens.color.successSoft, borderColor: designTokens.color.success, color: designTokens.color.textPrimary }, standardInfo: { backgroundColor: designTokens.color.infoSoft, borderColor: designTokens.color.info, color: designTokens.color.textPrimary } }
      },
      MuiDialog: {
        styleOverrides: { paper: { borderRadius: designTokens.radius.lg, border: `1px solid ${designTokens.color.borderSubtle}`, boxShadow: semanticShadows.dialog, backgroundImage: 'none' } }
      },
      MuiDialogTitle: {
        styleOverrides: { root: { fontSize: '20px', lineHeight: '28px', fontWeight: 600, textTransform: 'none' } }
      },
      MuiDrawer: {
        styleOverrides: { paper: { borderRight: `1px solid ${designTokens.color.borderSubtle}`, boxShadow: semanticShadows.drawer, backgroundImage: 'none' } }
      },
      MuiListItemButton: {
        styleOverrides: { root: { ...focusVisibleRing, minHeight: 36, borderRadius: designTokens.radius.sm, paddingTop: 6, paddingBottom: 6, '&.Mui-selected': { backgroundColor: designTokens.color.primarySoft }, '&.Mui-selected:hover': { backgroundColor: designTokens.color.primarySoft }, [coarseMobileTarget]: { minWidth: 44, minHeight: 44 } } }
      },
      MuiListItemText: {
        styleOverrides: { root: { margin: 0 }, primary: { fontSize: '.8125rem', lineHeight: 1.25, fontWeight: 500 } }
      },
      MuiDivider: { styleOverrides: { root: { borderColor: designTokens.color.borderSubtle } } },
      MuiLink: { styleOverrides: { root: { color: designTokens.color.primary, textDecoration: 'underline', textUnderlineOffset: '3px', textDecorationThickness: '1px', '&:hover': { color: designTokens.color.primaryHover, textDecoration: 'underline' } } } },
      MuiTooltip: { defaultProps: { arrow: true, enterDelay: 250 }, styleOverrides: { tooltip: { backgroundColor: designTokens.color.navBackground, fontSize: '.75rem', borderRadius: designTokens.radius.sm, padding: '7px 10px' }, arrow: { color: designTokens.color.navBackground } } },
      MuiSkeleton: { defaultProps: { animation: 'pulse' }, styleOverrides: { root: { backgroundColor: designTokens.color.surfaceHover, borderRadius: designTokens.radius.sm } } }
    },
    breakpoints: { values: { xs: 0, sm: 600, md: 900, lg: 1200, xl: 1536 } }
  };
  return createTheme(options);
}

export const appTheme = createAppTheme('tenant');
