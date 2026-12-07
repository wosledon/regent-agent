import { Box } from '@mui/material';
import { designTokens } from '../theme/theme';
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
        display: 'inline-flex',
        flexWrap: 'nowrap',
        maxWidth: '100%',
        gap: '2px',
        overflowX: 'auto',
        p: '3px',
        border: `1px solid ${designTokens.color.borderSubtle}`,
        borderRadius: designTokens.radius.sm,
        bgcolor: designTokens.color.surfaceHover,
        scrollbarWidth: 'none',
        '&::-webkit-scrollbar': { display: 'none' }
      }}
    >
      {options.map(option => {
        const active = value === option.value;
        return (
          <Button
            key={option.value}
            size="small"
            tone="neutral"
            aria-pressed={active}
            onClick={() => onChange(option.value)}
            sx={{
              minWidth: 0,
              minHeight: 32,
              px: 1.5,
              flexShrink: 0,
              whiteSpace: 'nowrap',
              borderRadius: designTokens.radius.xs,
              color: active ? designTokens.color.textPrimary : designTokens.color.textSecondary,
              bgcolor: active ? designTokens.color.surface : 'transparent',
              border: active ? `1px solid ${designTokens.color.borderSubtle}` : '1px solid transparent',
              boxShadow: active ? '0 1px 2px rgba(26,23,20,.06)' : 'none',
              '&:hover': {
                bgcolor: active ? designTokens.color.surface : designTokens.color.surfaceSelected,
                color: designTokens.color.textPrimary
              },
              '&:active': { transform: 'none' }
            }}
          >
            {option.label}
          </Button>
        );
      })}
    </Box>
  );
}
