import { useNavigate } from 'react-router-dom';
import { SemanticLink, Stack } from '@regent/ui-shared';

export interface WorkspaceTab {
  value: string;
  label: string;
  path: string;
}

export interface WorkspaceTabsProps {
  value: string;
  items: WorkspaceTab[];
  ariaLabel: string;
}

export function WorkspaceTabs({ value, items, ariaLabel }: WorkspaceTabsProps) {
  const navigate = useNavigate();
  if (items.length < 2) return null;
  return (
    <Stack component="nav" aria-label={ariaLabel} direction="row" border="bottom" overflow="auto" hideScrollbar>
      {items.map(item => {
        const active = item.value === value;
        return <SemanticLink key={item.value} href={item.path} variant="tab" active={active} aria-current={active ? 'page' : undefined} onClick={event => { event.preventDefault(); if (!active) navigate(item.path); }}>{item.label}</SemanticLink>;
      })}
    </Stack>
  );
}
