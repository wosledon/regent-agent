import { useId } from 'react';
import { Autocomplete, FormControl, FormHelperText, InputLabel, MenuItem, Select as MuiSelect, TextField, type SelectChangeEvent } from '@mui/material';
import { useFormFieldContext } from './formFieldContext';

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
  noOptionsText
}: SelectProps<T>) {
  const generatedId = useId();
  const field = useFormFieldContext();
  const controlId = id ?? field?.controlId ?? generatedId;
  const labelId = field?.labelId ?? `${controlId}-label`;
  const descriptionId = field?.descriptionId ?? (helperText ? `${controlId}-description` : undefined);
  const invalid = error ?? field?.invalid ?? false;
  const isRequired = required ?? field?.required ?? false;
  const isDisabled = disabled ?? field?.disabled ?? false;
  const showLabel = !field;
  if (searchable) {
    const selectedOption = options.find(option => option.value === value) ?? null;
    return <Autocomplete<SelectOption<T>>
      id={controlId}
      options={options}
      value={selectedOption}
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
      renderInput={params => <TextField
        {...params}
        label={showLabel ? label : undefined}
        error={invalid}
        required={isRequired}
        helperText={!field ? helperText : undefined}
        inputProps={{ ...params.inputProps, 'aria-label': label, 'aria-invalid': invalid || undefined }}
      />}
    />;
  }
  return (
    <FormControl fullWidth size="small" disabled={isDisabled} error={invalid} required={isRequired}>
      {showLabel ? <InputLabel id={labelId}>{label}</InputLabel> : null}
      <MuiSelect
        id={controlId}
        labelId={labelId}
        label={showLabel ? label : undefined}
        notched={showLabel}
        value={value}
        onChange={(event: SelectChangeEvent<T>) => onChange(event.target.value as T)}
        SelectDisplayProps={{
          'aria-labelledby': labelId,
          'aria-describedby': descriptionId,
          'aria-invalid': invalid || undefined,
          'aria-required': isRequired || undefined
        }}
      >
        {options.map(option => <MenuItem key={option.value} value={option.value}>{option.label}</MenuItem>)}
      </MuiSelect>
      {!field && helperText ? <FormHelperText id={descriptionId}>{helperText}</FormHelperText> : null}
    </FormControl>
  );
}
