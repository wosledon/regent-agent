import type { MouseEvent, ReactNode } from 'react';
import { useNavigate } from 'react-router-dom';
import { SemanticLink, type SemanticLinkProps } from '@regent/ui-shared';

export interface OperationsLinkProps extends Pick<SemanticLinkProps, 'sx'> {
  to: string;
  children: ReactNode;
}

export function OperationsLink({ to, children, sx }: OperationsLinkProps) {
  const navigate = useNavigate();
  const handleClick = (event: MouseEvent<HTMLAnchorElement>) => {
    if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    navigate(to);
  };

  return <SemanticLink href={to} onClick={handleClick} sx={sx}>{children}</SemanticLink>;
}
