import type { PropsWithChildren } from 'react';
import { Stack } from './Layout';

export interface FormGroupProps extends PropsWithChildren {
  disabled?: boolean;
}

export function FormGroup({ disabled = false, children }: FormGroupProps) {
  return <Stack component="fieldset" disabled={disabled} spacing={2} sx={{ border: 0, m: 0, p: 0, minWidth: 0 }}>{children}</Stack>;
}
