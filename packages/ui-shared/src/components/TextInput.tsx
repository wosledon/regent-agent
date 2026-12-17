import type { InputHTMLAttributes, ReactNode } from 'react';
import { InputAdornment, OutlinedInput, type OutlinedInputProps } from '@mui/material';
import { useFormFieldContext } from './formFieldContext';

export interface TextInputProps extends Omit<OutlinedInputProps, 'value' | 'onChange'> {
  value?: string;
  onChange?: (value: string) => void;
  startAdornment?: ReactNode;
  endAdornment?: ReactNode;
  inputProps?: InputHTMLAttributes<HTMLInputElement>;
  width?: number | string | { xs?: number | string; sm?: number | string; md?: number | string };
}

export function TextInput({ value, onChange, error, startAdornment, endAdornment, inputProps, id, required, disabled, fullWidth = true, width, sx, ...props }: TextInputProps) {
  const field = useFormFieldContext();
  const controlId = id ?? field?.controlId;
  const describedBy = field?.descriptionId ?? inputProps?.['aria-describedby'];
  const invalid = error ?? field?.invalid ?? false;
  const isRequired = required ?? field?.required ?? false;
  const isDisabled = disabled ?? field?.disabled ?? false;
  const explicitAriaLabel = inputProps?.['aria-label'];
  return (
    <OutlinedInput
      {...props}
      id={controlId}
      {...(value !== undefined ? { value } : {})}
      onChange={event => onChange?.(event.target.value)}
      required={isRequired}
      disabled={isDisabled}
      error={invalid}
      fullWidth={fullWidth}
      sx={[{ width }, ...(Array.isArray(sx) ? sx : sx ? [sx] : [])]}
      startAdornment={startAdornment ? <InputAdornment position="start">{startAdornment}</InputAdornment> : undefined}
      endAdornment={endAdornment ? <InputAdornment position="end">{endAdornment}</InputAdornment> : undefined}
      inputProps={{
        'aria-label': explicitAriaLabel ?? (field ? undefined : props.placeholder),
        'aria-labelledby': explicitAriaLabel ? undefined : field?.labelId,
        'aria-describedby': describedBy,
        'aria-invalid': invalid || undefined,
        'aria-required': isRequired || undefined,
        ...inputProps
      }}
    />
  );
}
