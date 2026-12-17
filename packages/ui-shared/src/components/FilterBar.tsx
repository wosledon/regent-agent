import type { ReactNode } from 'react';
import { Stack } from '@mui/material';

export interface FilterBarProps {
  children: ReactNode;
  action?: ReactNode;
}

export function FilterBar({ children, action }: FilterBarProps) {
  return (
    <Stack direction={{ xs: 'column', md: 'row' }} spacing={1.5} sx={{ alignItems: { xs: 'stretch', md: 'center' }, justifyContent: 'space-between', minWidth: 0 }}>
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ flexWrap: 'wrap', minWidth: 0, flex: 1, '& > *': { minWidth: 0 } }}>{children}</Stack>
      {action ? <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ flexShrink: 0, width: { xs: '100%', md: 'auto' }, '& > .MuiButton-root, & > .MuiLink-root': { width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44, md: 40 } } }}>{action}</Stack> : null}
    </Stack>
  );
}
