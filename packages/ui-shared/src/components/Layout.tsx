import { Children, Fragment, createContext, isValidElement, useContext, useId, type ElementType, type HTMLAttributes, type PropsWithChildren, type ReactNode } from 'react';
import { Box, Stack as MuiStack, type SxProps, type Theme } from '@mui/material';
import { Text } from './Text';
import { FormFieldContext } from './formFieldContext';
import { designTokens } from '../theme/theme';

type Responsive<T> = T | { xs?: T; sm?: T; md?: T; lg?: T; xl?: T };
type Alignment = 'flex-start' | 'center' | 'flex-end' | 'stretch' | 'baseline';
type Justification = 'flex-start' | 'center' | 'flex-end' | 'space-between' | 'space-around';

export interface StackProps extends PropsWithChildren, Omit<HTMLAttributes<HTMLDivElement>, 'color'> {
  component?: ElementType;
  direction?: Responsive<'row' | 'column'>;
  spacing?: Responsive<number>;
  wrap?: boolean;
  alignItems?: Responsive<Alignment>;
  justifyContent?: Responsive<Justification>;
  disabled?: boolean;
  flex?: Responsive<string>;
  gridColumn?: Responsive<string>;
  display?: Responsive<'flex' | 'none' | 'block' | 'grid'>;
  width?: Responsive<number | string>;
  minWidth?: Responsive<number | string>;
  maxWidth?: Responsive<number | string>;
  height?: Responsive<number | string>;
  minHeight?: Responsive<number | string>;
  padding?: Responsive<number>;
  paddingX?: Responsive<number>;
  paddingY?: Responsive<number>;
  paddingTop?: Responsive<number>;
  paddingBottom?: Responsive<number>;
  paddingLeft?: Responsive<number>;
  margin?: Responsive<number | string>;
  marginX?: Responsive<number | string>;
  marginTop?: Responsive<number>;
  background?: 'canvas' | 'surface' | 'transparent';
  border?: 'none' | 'all' | 'top' | 'bottom' | 'left' | 'right';
  borderTone?: 'default' | 'primary' | 'error';
  radius?: 'none' | 'small' | 'medium';
  overflow?: 'visible' | 'hidden' | 'auto';
  textAlign?: 'left' | 'center' | 'right';
  hideScrollbar?: boolean;
  sx?: SxProps<Theme>;
}

export function Stack({ component = 'div', direction = 'column', spacing = 2, wrap = false, alignItems, justifyContent, flex, gridColumn, display, width, minWidth = 0, maxWidth, height, minHeight, padding, paddingX, paddingY, paddingTop, paddingBottom, paddingLeft, margin, marginX, marginTop, background = 'transparent', border = 'none', borderTone = 'default', radius = 'none', overflow, textAlign, hideScrollbar = false, sx, children, ...props }: StackProps) {
  const styles = Array.isArray(sx) ? sx : sx ? [sx] : [];
  const borderColor = borderTone === 'default' ? 'divider' : `${borderTone}.main`;
  return <MuiStack component={component} direction={direction} spacing={spacing} useFlexGap={wrap} alignItems={alignItems} justifyContent={justifyContent} sx={[{ minWidth, flex, gridColumn, display, width, maxWidth, height, minHeight, p: padding, px: paddingX, py: paddingY, pt: paddingTop, pb: paddingBottom, pl: paddingLeft, m: margin, mx: marginX, mt: marginTop, bgcolor: background === 'surface' ? 'background.paper' : background === 'canvas' ? 'background.default' : 'transparent', overflow, textAlign, ...(hideScrollbar ? { scrollbarWidth: 'none', '&::-webkit-scrollbar': { display: 'none' } } : {}), borderRadius: radius === 'small' ? 1 : radius === 'medium' ? 2 : 0, ...(border === 'all' ? { border: 1, borderColor } : {}), ...(border === 'top' ? { borderTop: 1, borderColor } : {}), ...(border === 'bottom' ? { borderBottom: 1, borderColor } : {}), ...(border === 'left' ? { borderLeft: 3, borderColor } : {}), ...(border === 'right' ? { borderRight: 1, borderColor } : {}) }, wrap ? { flexWrap: 'wrap' } : {}, ...styles]} {...props}>{children}</MuiStack>;
}

export interface GridProps extends PropsWithChildren {
  columns?: number;
  spacing?: number;
  template?: Responsive<string>;
  alignItems?: 'start' | 'stretch' | 'center';
}

function visibleChildren(children: ReactNode, parentKey = 'grid'): Array<{ node: ReactNode; key: string }> {
  return Children.toArray(children).flatMap((child, index) => {
    const childKey = isValidElement(child) && child.key !== null ? String(child.key) : String(index);
    const key = `${parentKey}-${childKey}`;
    return isValidElement<{ children?: ReactNode }>(child) && child.type === Fragment
      ? visibleChildren(child.props.children, key)
      : [{ node: child, key }];
  });
}

export function Grid({ columns = 2, spacing = 2, template, alignItems = 'stretch', children }: GridProps) {
  const items = visibleChildren(children);
  const gridTemplateColumns = template ?? { xs: columns === 4 ? 'repeat(2, minmax(0, 1fr))' : 'minmax(0, 1fr)', md: `repeat(${columns}, minmax(0, 1fr))` };
  return (
    <Box sx={{ display: 'grid', gridTemplateColumns, gap: spacing, alignItems, width: '100%', minWidth: 0, '& > *': { minWidth: 0 } }}>
      {items.map(item => <Fragment key={item.key}>{item.node}</Fragment>)}
    </Box>
  );
}

export interface ContentContainerProps extends PropsWithChildren {
  maxWidth?: number | string;
  component?: ElementType;
  sx?: SxProps<Theme>;
}

const ContentContainerContext = createContext(false);

export function ContentContainer({ maxWidth = designTokens.layout.contentMaxWidth, component = 'div', sx, children }: ContentContainerProps) {
  const nested = useContext(ContentContainerContext);
  if (nested) return <>{children}</>;
  return (
    <ContentContainerContext.Provider value>
      <MuiStack
        component={component}
        spacing={2.5}
        sx={[{ width: '100%', maxWidth, mx: 'auto', minWidth: 0, px: { xs: 2, sm: 3, lg: 4 }, py: { xs: 2.5, sm: 3, lg: 3.5 } }, ...(Array.isArray(sx) ? sx : sx ? [sx] : [])]}
      >
        {children}
      </MuiStack>
    </ContentContainerContext.Provider>
  );
}

export interface PageHeaderProps {
  title: string;
  description?: string;
  actions?: ReactNode;
  eyebrow?: string;
  meta?: ReactNode;
}

export function PageHeader({ title, description, actions, eyebrow, meta }: PageHeaderProps) {
  return (
    <MuiStack direction={{ xs: 'column', sm: 'row' }} spacing={{ xs: 1.5, sm: 2 }} sx={{ alignItems: { sm: 'center' }, justifyContent: 'space-between' }}>
      <MuiStack spacing={0.75} sx={{ minWidth: 0, flex: { xs: '0 0 auto', sm: '1 1 420px' } }}>
        {eyebrow ? (
          <MuiStack direction="row" spacing={1} alignItems="center">
            <Box aria-hidden="true" sx={{ width: 6, height: 6, borderRadius: '50%', bgcolor: designTokens.color.primary }} />
            <Text variant="overline" color="text.secondary">{eyebrow}</Text>
          </MuiStack>
        ) : null}
        <Text variant="h1" component="h1" sx={{ maxWidth: '32ch' }}>{title}</Text>
        {description ? <Text variant="secondary" sx={{ maxWidth: '76ch' }}>{description}</Text> : null}
        {meta ? <MuiStack direction="row" spacing={1.5} sx={{ flexWrap: 'wrap', pt: 0.5 }}>{meta}</MuiStack> : null}
      </MuiStack>
      {actions ? <MuiStack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ width: { xs: '100%', sm: 'auto' }, flexShrink: 0, pb: { sm: 0.5 }, '& > .MuiButton-root': { width: { xs: '100%', sm: 'auto' }, minHeight: { xs: 44, sm: 40 } }, '& > .MuiLink-root': { display: { xs: 'flex', sm: 'inline-flex' }, alignItems: 'center', minHeight: { xs: 44, sm: 40 } } }}>{actions}</MuiStack> : null}
    </MuiStack>
  );
}

export interface SectionHeaderProps {
  title: string;
  description?: string;
  action?: ReactNode;
}

export function SectionHeader({ title, description, action }: SectionHeaderProps) {
  return (
    <MuiStack direction={{ xs: 'column', sm: 'row' }} spacing={1.5} sx={{ justifyContent: 'space-between', alignItems: { sm: 'flex-end' } }}>
      <MuiStack spacing={0.5} sx={{ minWidth: 0 }}>
        <Text variant="h2" component="h2">{title}</Text>
        {description ? <Text variant="secondary" sx={{ maxWidth: '72ch' }}>{description}</Text> : null}
      </MuiStack>
      {action}
    </MuiStack>
  );
}

export interface FormFieldProps extends PropsWithChildren {
  label: string;
  hint?: string;
  error?: string;
  required?: boolean;
  disabled?: boolean;
}

export function FormField({ label, hint, error, required = false, disabled = false, children }: FormFieldProps) {
  const generatedId = useId();
  const child = Children.toArray(children)[0];
  const childProps = child && typeof child === 'object' && 'props' in child ? child.props as Record<string, unknown> : {};
  const controlId = typeof childProps.id === 'string' && childProps.id ? childProps.id : generatedId;
  const labelId = `${controlId}-label`;
  const descriptionId = hint || error ? `${controlId}-description` : undefined;
  return (
    <FormFieldContext.Provider value={{ controlId, labelId, descriptionId, label, invalid: Boolean(error), required, disabled }}>
      <MuiStack spacing={0.75}>
        <Text component="label" id={labelId} htmlFor={controlId} variant="label" sx={{ color: error ? 'error.main' : 'text.primary' }}>
          {label}{required ? <Text component="span" color="error" aria-hidden="true"> *</Text> : null}
        </Text>
        {child}
        {error ? <Text id={descriptionId} variant="caption" color="error" role="alert">{error}</Text> : hint ? <Text id={descriptionId} variant="caption" color="text.secondary">{hint}</Text> : null}
      </MuiStack>
    </FormFieldContext.Provider>
  );
}
