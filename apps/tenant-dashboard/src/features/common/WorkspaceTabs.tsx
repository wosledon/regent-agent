import { Stack } from '@mui/material';
import { useNavigate } from 'react-router-dom';
import { SemanticLink } from '@regent/ui-shared';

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
    <Stack
      component="nav"
      aria-label={ariaLabel}
      direction="row"
      sx={{
        borderBottom: 1,
        borderColor: 'divider',
        overflowX: 'auto',
        scrollbarWidth: 'none',
        '&::-webkit-scrollbar': { display: 'none' }
      }}
    >
      {items.map(item => {
        const active = item.value === value;
        return (
          <SemanticLink
            key={item.value}
            href={item.path}
            underline="none"
            aria-current={active ? 'page' : undefined}
            onClick={event => {
              event.preventDefault();
              if (!active) navigate(item.path);
            }}
            sx={{
              display: 'inline-flex',
              alignItems: 'center',
              minHeight: 40,
              mr: 3,
              mb: '-1px',
              borderBottom: '2px solid',
              borderColor: active ? 'primary' : 'transparent',
              color: active ? 'text.primary' : 'text.secondary',
              fontWeight: active ? 600 : 500,
              fontSize: '.875rem',
              textDecoration: 'none',
              whiteSpace: 'nowrap',
              '&:hover': { color: 'text.primary', textDecoration: 'none' }
            }}
          >
            {item.label}
          </SemanticLink>
        );
      })}
    </Stack>
  );
}
