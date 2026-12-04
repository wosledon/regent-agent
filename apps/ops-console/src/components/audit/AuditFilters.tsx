import { useEffect, useId, useMemo, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, FilterBar, Select, Stack, Text, TextInput } from '@regent/ui-shared';
import type { OpsAuditQuery, OpsAuditSort } from '../../lib/api';
import {
  auditTextFilterLimits,
  validateAuditTextFilterDrafts,
  validateAuditTimestampDrafts,
  type AuditFilterDrafts
} from '../../lib/auditQuery';

export interface AuditFiltersProps {
  query: OpsAuditQuery;
  drafts: AuditFilterDrafts;
  action?: ReactNode;
  onChange: (changes: Record<string, string | null>) => void;
}

const sortOptions = [
  { value: 'createdAt', labelKey: 'auditPage.sortCreatedAt' },
  { value: 'operatorId', labelKey: 'auditPage.sortOperatorId' },
  { value: 'action', labelKey: 'auditPage.sortAction' },
  { value: 'target', labelKey: 'auditPage.sortTarget' },
  { value: 'id', labelKey: 'auditPage.sortId' }
] as const;

const textFilters = [
  { field: 'operator', labelKey: 'auditPage.operator', maximumLength: auditTextFilterLimits.operator },
  { field: 'action', labelKey: 'auditPage.action', maximumLength: auditTextFilterLimits.action },
  { field: 'target', labelKey: 'auditPage.target', maximumLength: auditTextFilterLimits.target },
  { field: 'requestId', labelKey: 'auditPage.requestId', maximumLength: auditTextFilterLimits.requestId },
  { field: 'tenantId', labelKey: 'auditPage.tenantId', maximumLength: auditTextFilterLimits.tenantId }
] as const;

type TextFilterField = typeof textFilters[number]['field'];
type TextFilterDrafts = Record<TextFilterField, string>;

function textFilterDrafts(drafts: AuditFilterDrafts): TextFilterDrafts {
  return {
    operator: drafts.operator,
    action: drafts.action,
    target: drafts.target,
    requestId: drafts.requestId,
    tenantId: drafts.tenantId
  };
}

type TimestampField = 'from' | 'to';
type TimestampDrafts = Record<TimestampField, string>;

function AuditTimestampFilters({ drafts: urlDrafts, onChange }: Pick<AuditFiltersProps, 'drafts' | 'onChange'>) {
  const { t } = useTranslation();
  const errorId = useId();
  const { from: urlFrom, to: urlTo } = urlDrafts;
  const [drafts, setDrafts] = useState<TimestampDrafts>(() => ({ from: urlFrom, to: urlTo }));
  const previousUrlDrafts = useRef<TimestampDrafts>({ from: urlFrom, to: urlTo });

  useEffect(() => {
    const previous = previousUrlDrafts.current;
    setDrafts(current => {
      if (previous.from === urlFrom && previous.to === urlTo) return current;
      return { from: urlFrom, to: urlTo };
    });
    previousUrlDrafts.current = { from: urlFrom, to: urlTo };
  }, [urlFrom, urlTo]);

  const validation = validateAuditTimestampDrafts(drafts);
  const change = (field: TimestampField, next: string) => {
    setDrafts(current => ({ ...current, [field]: next }));
  };
  const commit = () => {
    const nextValidation = validateAuditTimestampDrafts(drafts);
    if (!nextValidation.valid || (drafts.from === urlFrom && drafts.to === urlTo)) return;
    setDrafts({ from: nextValidation.from ?? '', to: nextValidation.to ?? '' });
    onChange({ from: nextValidation.from, to: nextValidation.to });
  };

  return <>
    {(['from', 'to'] as const).map(field => {
      const invalid = field === 'from' ? validation.fromInvalid : validation.toInvalid;
      const fieldError = invalid
        ? t('auditPage.invalidTimestamp')
        : field === 'to' && validation.rangeInvalid ? t('auditPage.invalidTimestampRange') : null;
      const describedBy = [invalid ? `${errorId}-${field}` : null, validation.rangeInvalid ? `${errorId}-range` : null]
        .filter(Boolean).join(' ') || undefined;
      return <Stack key={field} spacing={0.5} sx={{ width: { xs: '100%', sm: 230 } }}>
        <TextInput value={drafts[field]} onChange={value => change(field, value)} onBlur={commit}
          onKeyDown={event => {
            if (event.key !== 'Enter') return;
            event.preventDefault();
            commit();
          }}
          error={invalid || validation.rangeInvalid} placeholder={t(`auditPage.${field}Placeholder`)}
          inputProps={{ 'aria-label': t(`auditPage.${field}`), 'aria-describedby': describedBy }} />
        {fieldError ? <Text id={field === 'to' && validation.rangeInvalid ? `${errorId}-range` : `${errorId}-${field}`}
          variant="caption" color="error" role="alert">{fieldError}</Text> : null}
      </Stack>;
    })}
  </>;
}

function AuditTextFilters({ drafts: urlDrafts, onChange }: Pick<AuditFiltersProps, 'drafts' | 'onChange'>) {
  const { t } = useTranslation();
  const errorId = useId();
  const [drafts, setDrafts] = useState<TextFilterDrafts>(() => textFilterDrafts(urlDrafts));
  const activeDrafts = useMemo<TextFilterDrafts>(() => textFilterDrafts(urlDrafts), [urlDrafts]);
  const previousActive = useRef(activeDrafts);

  useEffect(() => {
    const previous = previousActive.current;
    setDrafts(current => {
      const next = { ...current };
      let changed = false;
      for (const { field } of textFilters) {
        if (previous[field] !== activeDrafts[field]) {
          next[field] = activeDrafts[field];
          changed = true;
        }
      }
      return changed ? next : current;
    });
    previousActive.current = activeDrafts;
  }, [activeDrafts]);

  const validation = validateAuditTextFilterDrafts(drafts);
  const activeValidation = validateAuditTextFilterDrafts(activeDrafts);
  const textFiltersDirty = textFilters.some(({ field }) =>
    (drafts[field].trim() || null) !== (activeDrafts[field].trim() || null)
  );
  const textFiltersChanged = !activeValidation.valid || textFilters.some(({ field }) =>
    validation.values[field] !== activeValidation.values[field]
  );
  const applyTextFilters = () => {
    if (!textFiltersDirty || !validation.valid) return;
    const canonicalDrafts = { ...drafts };
    for (const { field } of textFilters) canonicalDrafts[field] = validation.values[field] ?? '';
    setDrafts(canonicalDrafts);
    if (textFiltersChanged) {
      onChange(Object.fromEntries(textFilters.map(({ field }) => [field, validation.values[field]])));
    }
  };

  return <>
    {textFilters.map(({ field, labelKey, maximumLength }) => {
      const error = validation.errors[field];
      const invalid = Boolean(error);
      const fieldErrorId = `${errorId}-${field}`;
      const fieldError = error === 'tooLong'
        ? t('auditPage.textFilterTooLong', { max: maximumLength })
        : error === 'unsafe' ? t('auditPage.unsafeTextFilter') : null;
      return <Stack key={field} spacing={0.5} sx={{ width: { xs: '100%', sm: 180 } }}>
        <TextInput value={drafts[field]} error={invalid}
          onChange={value => setDrafts(current => ({ ...current, [field]: value }))}
          placeholder={t(labelKey)} inputProps={{
            'aria-label': t(labelKey),
            'aria-describedby': invalid ? fieldErrorId : undefined,
            maxLength: maximumLength
          }} />
        {fieldError ? <Text id={fieldErrorId} variant="caption" color="error" role="alert">
          {fieldError}
        </Text> : null}
      </Stack>;
    })}
    <Button tone="primary" onClick={applyTextFilters} disabled={!textFiltersDirty}>{t('auditPage.applyFilters')}</Button>
  </>;
}

export function AuditFilters({ query, drafts, action, onChange }: AuditFiltersProps) {
  const { t } = useTranslation();

  return <FilterBar action={action}>
    <AuditTextFilters drafts={drafts} onChange={onChange} />
    <AuditTimestampFilters drafts={drafts} onChange={onChange} />
    <Select<OpsAuditSort>
      label={t('auditPage.sort')}
      value={(query.sort ?? 'createdAt') as OpsAuditSort}
      options={sortOptions.map(option => ({ value: option.value, label: t(option.labelKey) }))}
      onChange={value => onChange({ sort: value })}
    />
    <Select<'asc' | 'desc'>
      label={t('auditPage.direction')}
      value={query.direction === 'asc' ? 'asc' : 'desc'}
      options={[
        { value: 'asc', label: t('auditPage.ascending') },
        { value: 'desc', label: t('auditPage.descending') }
      ]}
      onChange={value => onChange({ direction: value })}
    />
  </FilterBar>;
}
