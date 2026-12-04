import { describe, expect, it } from 'vitest';
import { createAppTheme, designTokens, semanticShadows } from './theme';

function styleOverride(component: string, slot: string) {
  const components = createAppTheme().components as unknown as Record<string, { styleOverrides?: Record<string, unknown> }> | undefined;
  return components?.[component]?.styleOverrides?.[slot] as Record<string, unknown> | undefined;
}

describe('createAppTheme interaction tokens', () => {
  it('keeps a high-contrast focus-visible ring independent of elevation', () => {
    expect(styleOverride('MuiButtonBase', 'root')).toMatchObject({
      '&.Mui-focusVisible, &:focus-visible': {
        outline: `2px solid ${designTokens.color.focusLight}`,
        outlineOffset: 2
      }
    });
    expect(styleOverride('MuiButton', 'root')).toMatchObject({
      '&.Mui-focusVisible, &:focus-visible': {
        outline: `2px solid ${designTokens.color.focusLight}`,
        outlineOffset: 2
      }
    });
    expect(styleOverride('MuiIconButton', 'root')).toMatchObject({
      '&.Mui-focusVisible, &:focus-visible': {
        outline: `2px solid ${designTokens.color.focusLight}`,
        outlineOffset: 2
      }
    });
    expect(styleOverride('MuiListItemButton', 'root')).toMatchObject({
      '&.Mui-focusVisible, &:focus-visible': {
        outline: `2px solid ${designTokens.color.focusLight}`,
        outlineOffset: 2
      }
    });
  });

  it('uses 44px targets only for coarse pointer layouts up to 599px', () => {
    const media = '@media (pointer: coarse) and (max-width: 599px)';
    for (const [component, slot] of [
      ['MuiButtonBase', 'root'],
      ['MuiButton', 'root'],
      ['MuiIconButton', 'root'],
      ['MuiListItemButton', 'root'],
      ['MuiOutlinedInput', 'root'],
      ['MuiSelect', 'root']
    ] as const) {
      expect(styleOverride(component, slot)).toMatchObject({
        [media]: { minWidth: 44, minHeight: 44 }
      });
    }
  });

  it('uses accessible outlined boundaries, placeholders and inline link affordances', () => {
    expect(styleOverride('MuiButton', 'outlined')).toMatchObject({ borderColor: designTokens.color.borderControl });
    expect(styleOverride('MuiOutlinedInput', 'notchedOutline')).toMatchObject({ borderColor: designTokens.color.borderControl });
    expect(styleOverride('MuiOutlinedInput', 'input')).toMatchObject({
      '&::placeholder': { color: designTokens.color.textTertiary, opacity: 1 }
    });
    expect(styleOverride('MuiLink', 'root')).toMatchObject({ textDecoration: 'underline' });
  });

  it('supplies MUI shadow slots from a restrained semantic scale', () => {
    const theme = createAppTheme();
    expect(theme.shadows).toHaveLength(25);
    expect(theme.shadows.slice(0, 4)).toEqual([
      semanticShadows.none,
      semanticShadows.menu,
      semanticShadows.dialog,
      semanticShadows.drawer
    ]);
    expect(styleOverride('MuiMenu', 'paper')).toMatchObject({ boxShadow: semanticShadows.menu });
    expect(styleOverride('MuiPopover', 'paper')).toMatchObject({ boxShadow: semanticShadows.menu });
    expect(styleOverride('MuiDialog', 'paper')).toMatchObject({ boxShadow: semanticShadows.dialog });
    expect(styleOverride('MuiDrawer', 'paper')).toMatchObject({ boxShadow: semanticShadows.drawer });
    expect(styleOverride('MuiDialogTitle', 'root')).toMatchObject({
      fontSize: '20px',
      lineHeight: '28px',
      fontWeight: 600,
      textTransform: 'none'
    });
  });
});
