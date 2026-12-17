import { Checkbox, FormControlLabel } from '@mui/material';
import { designTokens } from '../theme/theme';

export interface CheckboxFieldProps {
  label: string;
  checked: boolean;
  onChange: (checked: boolean) => void;
  disabled?: boolean;
  required?: boolean;
  name?: string;
}

export function CheckboxField({ label, checked, onChange, disabled, required, name }: CheckboxFieldProps) {
  return (
    <FormControlLabel
      label={label}
      disabled={disabled}
      required={required}
      sx={{ alignItems: 'flex-start', gap: 1, ml: 0, mr: 0, color: 'text.primary', '& .MuiFormControlLabel-label': { fontSize: '.875rem', lineHeight: 1.5 }, '& .MuiCheckbox-root': { p: 0, mt: '2px', color: 'text.secondary', '&.Mui-checked': { color: designTokens.color.primary } } }}
      control={<Checkbox name={name} checked={checked} onChange={event => onChange(event.target.checked)} inputProps={{ 'aria-label': label }} />}
    />
  );
}
