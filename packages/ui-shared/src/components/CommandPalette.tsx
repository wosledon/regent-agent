import { useEffect, useMemo, useRef, useState } from 'react';
import { Box, Dialog, InputBase, List, ListItemButton, Stack } from '@mui/material';
import { Text } from './Text';
import { Icon } from './Icon';
import type { WorkspaceNavItem } from './WorkspaceShell';

export interface CommandPaletteLabels {
  search: string;
  placeholder: string;
  empty: string;
  close: string;
}

export interface CommandPaletteProps {
  open: boolean;
  items: ReadonlyArray<WorkspaceNavItem>;
  labels: CommandPaletteLabels;
  onClose: () => void;
  onNavigate: (path: string) => void;
}

export function CommandPalette({ open, items, labels, onClose, onNavigate }: CommandPaletteProps) {
  const [query, setQuery] = useState('');
  const [activeIndex, setActiveIndex] = useState(0);
  const inputRef = useRef<HTMLInputElement>(null);
  const normalized = query.trim().toLocaleLowerCase();
  const results = useMemo(() => items.filter(item => `${item.label} ${item.path}`.toLocaleLowerCase().includes(normalized)), [items, normalized]);

  useEffect(() => {
    if (!open) return;
    const timer = window.setTimeout(() => inputRef.current?.focus(), 0);
    return () => window.clearTimeout(timer);
  }, [open]);

  const choose = (index: number) => {
    const item = results[index];
    if (!item) return;
    onNavigate(item.path);
    onClose();
  };

  return (
    <Dialog open={open} onClose={onClose} fullWidth maxWidth="sm" aria-label={labels.search} slotProps={{ paper: { sx: { mt: 8, borderRadius: 3, borderColor: 'border.default', bgcolor: 'background.paper' } } }}>
      <Stack direction="row" spacing={1.5} sx={{ p: 2, alignItems: 'center', borderBottom: 1, borderColor: 'divider' }}>
        <Icon name="search" sx={{ color: 'primary.main' }} />
        <InputBase
          inputRef={inputRef} value={query} placeholder={labels.placeholder} inputProps={{ 'aria-label': labels.placeholder }}
          onChange={event => { setQuery(event.target.value); setActiveIndex(0); }}
          onKeyDown={event => {
            if (event.key === 'ArrowDown') { event.preventDefault(); setActiveIndex(index => Math.min(results.length - 1, index + 1)); }
            if (event.key === 'ArrowUp') { event.preventDefault(); setActiveIndex(index => Math.max(0, index - 1)); }
            if (event.key === 'Enter') { event.preventDefault(); choose(activeIndex); }
            if (event.key === 'Escape') onClose();
          }}
          sx={{ flex: 1, fontSize: '1rem' }}
        />
        <Text variant="caption" color="text.secondary">Ctrl K</Text>
      </Stack>
      <List disablePadding sx={{ p: 1, maxHeight: 360, overflowY: 'auto' }} role="listbox" aria-label={labels.placeholder}>
        {results.map((item, index) => (
          <ListItemButton
            key={item.key} component="li" role="option" aria-selected={index === activeIndex} selected={index === activeIndex}
            onMouseEnter={() => setActiveIndex(index)} onClick={() => choose(index)}
            sx={{ borderRadius: 1.5, minHeight: 48, gap: 1.5 }}
          >
            <Icon name={item.icon ?? 'chevronRight'} sx={{ color: index === activeIndex ? 'primary.main' : 'text.secondary' }} />
            <Box sx={{ flex: 1, minWidth: 0 }}><Text variant="bodyStrong">{item.label}</Text><Text variant="caption" color="text.secondary" sx={{ display: 'block' }}>{item.path}</Text></Box>
            <Icon name="chevronRight" sx={{ fontSize: 16, color: 'text.secondary' }} />
          </ListItemButton>
        ))}
        {results.length === 0 ? <Box sx={{ p: 3, textAlign: 'center' }}><Text color="text.secondary">{labels.empty}</Text></Box> : null}
      </List>
    </Dialog>
  );
}
