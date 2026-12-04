import { Box } from '@mui/material';
import { Button } from './Button';

export interface SegmentedOption<T extends string> {
  value: T;
  label: string;
}

export interface SegmentedControlProps<T extends string> {
  value: T;
  options: ReadonlyArray<SegmentedOption<T>>;
  onChange: (value: T) => void;
  ariaLabel: string;
}

export function SegmentedControl<T extends string>({ value, options, onChange, ariaLabel }: SegmentedControlProps<T>) {
  return (
    <Box
      role="group"
      aria-label={ariaLabel}
      sx={{
        display: 'flex',
        flexWrap: 'nowrap',
        gap: 0.5,
        maxWidth: '100%',
        overflowX: 'auto',
        px: 0.5,
        mx: -0.5,
        scrollbarWidth: 'none',
        '&::-webkit-scrollbar': { display: 'none' }
      }}
    >
      {options.map(option => (
        <Button
          key={option.value}
          size="small"
          tone={value === option.value ? 'primary' : 'neutral'}
          aria-pressed={value === option.value}
          onClick={() => onChange(option.value)}
          sx={{ minWidth: 0, px: 1.25, flexShrink: 0, whiteSpace: 'nowrap' }}
        >
          {option.label}
        </Button>
      ))}
    </Box>
  );
}
