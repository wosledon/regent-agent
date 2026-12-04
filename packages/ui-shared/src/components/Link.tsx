import type { LinkProps } from '@mui/material';
import { Link as MuiLink } from '@mui/material';

export interface SemanticLinkProps extends LinkProps {
  href: string;
}

export function SemanticLink({ href, children, underline = 'always', ...props }: SemanticLinkProps) {
  return <MuiLink href={href} underline={underline} {...props}>{children}</MuiLink>;
}
