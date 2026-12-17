import type { IconButtonProps } from '@mui/material';
import { IconButton as MuiIconButton } from '@mui/material';

export interface SemanticIconButtonProps extends IconButtonProps {
  label: string;
  tooltip?: string;
}

export function SemanticIconButton({ label, tooltip, children, ...props }: SemanticIconButtonProps) {
  return <MuiIconButton aria-label={label} title={tooltip} {...props}>{children}</MuiIconButton>;
}
