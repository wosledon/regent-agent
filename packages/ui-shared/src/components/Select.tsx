import { useId } from 'react';
import { Autocomplete, FormControl, MenuItem, Select as MuiSelect, Stack, TextField, type SelectChangeEvent } from '@mui/material';
import { designTokens } from '../theme/theme';
import { useFormFieldContext } from './formFieldContext';
import { Text } from './Text';

export interface SelectOption<T extends string = string> {
  value: T;
  label: string;
}

export interface SelectProps<T extends string = string> {
  label: string;
  value: T;
  options: ReadonlyArray<SelectOption<T>>;
  onChange: (value: T) => void;
  disabled?: boolean;
  error?: boolean;
  required?: boolean;
  id?: string;
  helperText?: string;
  searchable?: boolean;
  onSearchChange?: (value: string) => void;
  onClear?: () => void;
  loading?: boolean;
  noOptionsText?: string;
  minWidth?: number;
}

export function Select<T extends string = string>({
  label,
  value,
  options,
  onChange,
  disabled,
  error,
  required,
  id,
  helperText,
  searchable = false,
  onSearchChange,
  onClear,
  loading = false,
  noOptionsText,
  minWidth = 160
}: SelectProps<T>) {
  const generatedId = useId();
  const field = useFormFieldContext();
  const controlId = id ?? field?.controlId ?? generatedId;
  const labelId = field?.labelId ?? `${controlId}-label`;
  const descriptionId = field?.descriptionId ?? (helperText || error ? `${controlId}-description` : undefined);
  const invalid = error ?? field?.invalid ?? false;
  const isRequired = required ?? field?.required ?? false;
  const isDisabled = disabled ?? field?.disabled ?? false;
  const showLabel = !field;
  const labelNode = showLabel ? (
    <Text component="label" id={labelId} htmlFor={controlId} variant="label"
      sx={{ color: invalid ? 'error.main' : 'text.primary' }}>
      {label}{isRequired ? <Text component="span" color="error" aria-hidden="true"> *</Text> : null}
    </Text>
  ) : null;
  const feedback = showLabel && (error || helperText)
    ? <Text id={descriptionId} variant="caption" color={error ? 'error' : 'text.secondary'} role={error ? 'alert' : undefined}>{error ? helperText ?? ' ' : helperText}</Text>
    : null;

  if (searchable) {
    const control = (
      <Autocomplete<SelectOption<T>>
        id={controlId}
        options={options}
        value={options.find(option => option.value === value) ?? null}
        onChange={(_event, option) => option ? onChange(option.value) : onClear?.()}
        onInputChange={(_event, inputValue, reason) => {
          if (reason === 'input' || reason === 'clear') onSearchChange?.(inputValue);
        }}
        getOptionLabel={option => option.label}
        isOptionEqualToValue={(option, selected) => option.value === selected.value}
        filterOptions={onSearchChange ? searchOptions => searchOptions : undefined}
        loading={loading}
        noOptionsText={noOptionsText}
        disabled={isDisabled}
        fullWidth
        sx={{ minWidth: { xs: '100%', sm: minWidth } }}
        renderInput={params => <TextField
          {...params}
          size="small"
          placeholder={value ? undefined : label}
          error={invalid}
          required={isRequired}
          inputProps={{
            ...params.inputProps,
            'aria-label': showLabel ? undefined : label,
            'aria-labelledby': showLabel ? labelId : field?.labelId,
            'aria-describedby': descriptionId,
            'aria-invalid': invalid || undefined,
            'aria-required': isRequired || undefined
          }}
        />}
      />
    );
    if (!showLabel) return control;
    return <Stack spacing={0.75}>{labelNode}{control}{feedback}</Stack>;
  }

  const control = (
    <FormControl fullWidth size="small" disabled={isDisabled} error={invalid} required={isRequired} sx={{ minWidth: { xs: '100%', sm: minWidth } }}>
      <MuiSelect
        id={controlId}
        displayEmpty
        renderValue={selected => options.find(option => option.value === selected)?.label ?? String(selected)}
        labelId={showLabel ? labelId : field?.labelId}
        value={value}
        onChange={(event: SelectChangeEvent<T>) => onChange(event.target.value as T)}
        SelectDisplayProps={{
          'aria-labelledby': showLabel ? labelId : field?.labelId,
          'aria-describedby': descriptionId,
          'aria-invalid': invalid || undefined,
          'aria-required': isRequired || undefined
        }}
        sx={{
          minHeight: 40,
          borderRadius: designTokens.radius.sm,
          fontSize: '.875rem',
          '& .MuiSelect-select': { py: '8px', fontSize: '.875rem', borderRadius: designTokens.radius.sm }
        }}
      >
        {options.map(option => <MenuItem key={option.value} value={option.value}>{option.label}</MenuItem>)}
      </MuiSelect>
    </FormControl>
  );
  if (!showLabel) return control;
  return <Stack spacing={0.75}>{labelNode}{control}{feedback}</Stack>;
}
