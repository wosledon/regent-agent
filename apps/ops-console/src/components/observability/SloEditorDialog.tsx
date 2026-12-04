import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, DetailList, FormField, Grid, Select, Stack, Text, TextInput } from '@regent/ui-shared';
import { OperationsDialog } from '../OperationsDialog';
import { LocalizedErrorState } from '../LocalizedStates';
import type { SloDefinition } from '../../lib/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { localizedOpsErrorMessage } from '../../lib/errorMessages';
import { useOpsFormatter } from '../../lib/formatting';
import {
  emptySloDraft, sloDraft, validateSloDraft, type SloDraft, type SloDraftErrors
} from '../../lib/observabilityPresentation';

export interface SloEditorDialogProps {
  definition?: SloDefinition;
  pending: boolean;
  error?: unknown;
  versionConflict?: boolean;
  reloadPending?: boolean;
  onReload?: () => void;
  onClose: () => void;
  onSave: (draft: SloDraft) => void;
}

export function SloEditorDialog({ definition, pending, error, versionConflict = false, reloadPending = false, onReload, onClose, onSave }: SloEditorDialogProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const [draft, setDraft] = useState<SloDraft>(() => definition ? sloDraft(definition) : emptySloDraft());
  const [reviewOpen, setReviewOpen] = useState(false);
  const errors: SloDraftErrors = validateSloDraft(draft);
  const valid = Object.keys(errors).length === 0;
  const update = <K extends keyof SloDraft>(key: K, value: SloDraft[K]) => setDraft(current => ({ ...current, [key]: value }));
  const errorText = (key: keyof SloDraft) => errors[key] ? t(`observabilityPage.validation.${errors[key]}`) : undefined;
  const windowOptions = [...new Set(['1', '7', '30', '90', '365', '366', draft.windowDays])]
    .sort((left, right) => Number(left) - Number(right));
  const title = reviewOpen ? t('observabilityPage.confirmSaveSloTitle')
    : definition ? t('observabilityPage.editSloTitle', { name: definition.name }) : t('observabilityPage.createSloTitle');

  return <OperationsDialog open wide title={title} loading={pending} onClose={onClose} actions={reviewOpen ? <>
    <Button tone="neutral" onClick={() => setReviewOpen(false)} disabled={pending} sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('observabilityPage.backToEdit')}</Button>
    <Button tone="primary" onClick={() => { setReviewOpen(false); onSave(draft); }} loading={pending}
      sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('observabilityPage.confirmSaveSlo')}</Button>
  </> : <>
    <Button tone="neutral" onClick={onClose} disabled={pending} sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('common.cancel')}</Button>
    <Button tone="primary" onClick={() => { if (valid && !pending && !versionConflict) setReviewOpen(true); }}
      disabled={!valid || versionConflict} loading={pending} sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('observabilityPage.saveSlo')}</Button>
  </>}>
    {reviewOpen ? <Stack spacing={2}>
      <Text variant="secondary">{t('observabilityPage.confirmSaveSloDescription', {
        name: draft.name.trim(), metric: draft.metric.trim(), target: format.percent(Number(draft.target), { maximumFractionDigits: 2 }),
        window: t('observabilityPage.windowDaysValue', { days: format.number(Number(draft.windowDays)) }),
        version: definition ? format.number(definition.version) : t('observabilityPage.newVersion')
      })}</Text>
      <DetailList dense columns={2} items={[
        { label: t('observabilityPage.nameLabel'), value: draft.name.trim() },
        { label: t('observabilityPage.metricLabel'), value: draft.metric.trim() },
        { label: t('observabilityPage.targetLabel'), value: format.percent(Number(draft.target), { maximumFractionDigits: 2 }) },
        { label: t('observabilityPage.windowLabel'), value: t('observabilityPage.windowDaysValue', { days: format.number(Number(draft.windowDays)) }) },
        { label: t('observabilityPage.dimensionLabel'), value: domainLabel(draft.dimension) },
        { label: t('observabilityPage.version'), value: definition ? format.number(definition.version) : t('observabilityPage.newVersion') }
      ]} />
    </Stack> : <>
      {definition ? <DetailList dense columns={2} items={[
        { label: t('observabilityPage.version'), value: format.number(definition.version) },
        { label: t('observabilityPage.dimension'), value: domainLabel(definition.dimension) }
      ]} /> : null}
      <Grid columns={2}>
        <FormField label={t('observabilityPage.nameLabel')} required error={errorText('name')}>
          <TextInput value={draft.name} disabled={pending || Boolean(definition)} onChange={value => update('name', value)} inputProps={{ 'aria-label': t('observabilityPage.nameAria') }} />
        </FormField>
        <FormField label={t('observabilityPage.metricLabel')} required error={errorText('metric')}>
          <TextInput value={draft.metric} disabled={pending} onChange={value => update('metric', value)} inputProps={{ 'aria-label': t('observabilityPage.metricAria') }} />
        </FormField>
        <FormField label={t('observabilityPage.targetLabel')} required error={errorText('target')} hint={t('observabilityPage.targetHint')}>
          <TextInput value={draft.target} disabled={pending} onChange={value => update('target', value)} inputProps={{ inputMode: 'decimal', 'aria-label': t('observabilityPage.targetAria') }} />
        </FormField>
        <FormField label={t('observabilityPage.windowLabel')} required error={errorText('windowDays')}>
          <Select label={t('observabilityPage.windowLabel')} value={draft.windowDays} disabled={pending} onChange={value => update('windowDays', value)}
            options={windowOptions.map(value => ({ value, label: t('observabilityPage.windowDaysValue', { days: format.number(Number(value)) }) }))} />
        </FormField>
        <FormField label={t('observabilityPage.minimumSampleCountLabel')} required error={errorText('minimumSampleCount')}>
          <TextInput value={draft.minimumSampleCount} disabled={pending} onChange={value => update('minimumSampleCount', value)}
            inputProps={{ inputMode: 'numeric', 'aria-label': t('observabilityPage.minimumSampleCountAria') }} />
        </FormField>
        <FormField label={t('observabilityPage.dimensionLabel')} required>
          <Select label={t('observabilityPage.dimensionLabel')} value={draft.dimension} disabled={pending} onChange={value => update('dimension', value)}
            options={(['Global', 'TenantService'] as const).map(value => ({ value, label: domainLabel(value) }))} />
        </FormField>
        {draft.dimension === 'TenantService' ? <>
          <FormField label={t('observabilityPage.tenantDimensionLabel')} required error={errorText('tenantId')}>
            <TextInput value={draft.tenantId} disabled={pending} onChange={value => update('tenantId', value)} inputProps={{ 'aria-label': t('observabilityPage.tenantDimensionAria') }} />
          </FormField>
          <FormField label={t('observabilityPage.serviceDimensionLabel')} required error={errorText('serviceName')}>
            <TextInput value={draft.serviceName} disabled={pending} onChange={value => update('serviceName', value)} inputProps={{ 'aria-label': t('observabilityPage.serviceDimensionAria') }} />
          </FormField>
        </> : null}
      </Grid>
      {definition ? <Text variant="caption">{t('observabilityPage.sloVersionHint', { version: format.number(definition.version) })}</Text> : null}
      {versionConflict ? <Stack spacing={1}>
        <LocalizedErrorState inline message={t('common.errors.versionConflict')} />
        {onReload ? <Button tone="secondary" onClick={onReload} loading={reloadPending} disabled={pending}
          sx={{ width: { xs: '100%', md: 'auto' }, minHeight: { xs: 44 } }}>{t('observabilityPage.reloadLatest')}</Button> : null}
      </Stack> : error ? <LocalizedErrorState inline message={localizedOpsErrorMessage(error, t)} /> : null}
    </>}
  </OperationsDialog>;
}
