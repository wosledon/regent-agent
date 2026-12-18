import { useId, type InputHTMLAttributes, type ReactNode } from 'react';
import { InputAdornment, OutlinedInput, Stack, type OutlinedInputProps } from '@mui/material';
import { useFormFieldContext } from './formFieldContext';
import { Text } from './Text';

export interface TextInputProps extends Omit<OutlinedInputProps, 'value' | 'onChange'> {
  value?: string;
  onChange?: (value: string) => void;
  startAdornment?: ReactNode;
  endAdornment?: ReactNode;
  inputProps?: InputHTMLAttributes<HTMLInputElement>;
  label?: string;
  width?: number | string | { xs?: number | string; sm?: number | string; md?: number | string };
}

export function TextInput({ value, onChange, error, startAdornment, endAdornment, inputProps, id, label, required, disabled, fullWidth = true, width, sx, ...props }: TextInputProps) {
  const generatedId = useId();
  const field = useFormFieldContext();
  const controlId = id ?? field?.controlId ?? generatedId;
  const describedBy = field?.descriptionId ?? inputProps?.['aria-describedby'];
  const invalid = error ?? field?.invalid ?? false;
  const isRequired = required ?? field?.required ?? false;
  const isDisabled = disabled ?? field?.disabled ?? false;
  const explicitAriaLabel = inputProps?.['aria-label'];
  const visibleLabel = field ? undefined : label ?? explicitAriaLabel;
  const visibleLabelId = visibleLabel ? `${controlId}-label` : undefined;
  const control = (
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
        'aria-labelledby': visibleLabelId ?? (explicitAriaLabel ? undefined : field?.labelId),
        'aria-describedby': describedBy,
        'aria-invalid': invalid || undefined,
        'aria-required': isRequired || undefined,
        ...inputProps
      }}
    />
  );
  if (!visibleLabel) return control;
  return <Stack spacing={0.75} sx={{ minWidth: 0 }}>
    <Text component="label" id={visibleLabelId} htmlFor={controlId} variant="label" sx={{ color: invalid ? 'error.main' : 'text.primary' }}>
      {visibleLabel}{isRequired ? <Text component="span" color="error" aria-hidden="true"> *</Text> : null}
    </Text>
    {control}
  </Stack>;
}
