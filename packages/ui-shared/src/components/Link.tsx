import type { LinkProps } from '@mui/material';
import { Link as MuiLink } from '@mui/material';

export interface SemanticLinkProps extends Omit<LinkProps, 'sx' | 'variant'> {
  href: string;
  variant?: 'inline' | 'action' | 'tab';
  active?: boolean;
}

export function SemanticLink({ href, children, underline = 'always', variant = 'inline', active = false, ...props }: SemanticLinkProps) {
  const variantStyles = variant === 'action'
    ? { minHeight: 44, width: '100%', display: 'inline-flex', alignItems: 'center', justifyContent: 'center', gap: 0.5 }
    : variant === 'tab'
      ? { display: 'inline-flex', alignItems: 'center', minHeight: 44, mr: 3, mb: '-1px', borderBottom: '2px solid', borderColor: active ? 'primary.main' : 'transparent', color: active ? 'text.primary' : 'text.secondary', fontWeight: active ? 600 : 500, fontSize: '.875rem', textDecoration: 'none', whiteSpace: 'nowrap', '&:hover': { color: 'text.primary', textDecoration: 'none' } }
      : {};
  return <MuiLink href={href} underline={variant === 'tab' ? 'none' : underline} sx={variantStyles} {...props}>{children}</MuiLink>;
}
