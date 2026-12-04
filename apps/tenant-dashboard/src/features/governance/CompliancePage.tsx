import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Button, Card, ContentContainer, DetailList, EmptyState, FormField, PageHeader,
  Select, Stack, StatusChip, Text, TextInput, type ChipTone
} from '@regent/ui-shared';
import { useTranslation } from 'react-i18next';
import { LocalizedErrorState } from '../common/LocalizedErrorState';
import { LocalizedLoadingState } from '../common/LocalizedLoadingState';
import { LocalizedMutationFeedback } from '../common/LocalizedMutationFeedback';
import { LocalizedReadOnlyNotice } from '../common/LocalizedReadOnlyNotice';
import { useTenantPermissions } from '../../hooks/useTenantPermissions';
import { api } from '../../lib/api-client/api';
import { useDomainLabels } from '../../lib/domainLabels';
import type { ComplianceProfile } from '../../lib/domain-types';
import { localizedIntegerRangeError } from '../../lib/localizedValidation';

function complianceStatusTone(status: string): ChipTone {
  if (status === 'Active') return 'success';
  if (status === 'Draft' || status === 'Pending') return 'warning';
  if (status === 'Disabled' || status === 'Failed') return 'error';
  return 'neutral';
}

export function CompliancePage() {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const queryClient = useQueryClient();
  const { canWriteTenant, runWrite } = useTenantPermissions();
  const writeDisabled = !canWriteTenant;
  const { data, isLoading, error } = useQuery({ queryKey: ['compliance'], queryFn: api.compliance });
  const [draft, setDraft] = useState<ComplianceProfile | null>(null);
  const [retentionDraft, setRetentionDraft] = useState<string | null>(null);
  const profile = draft ?? data;
  const retentionValue = retentionDraft ?? String(profile?.onlineRetentionDays ?? '');
  const dirty = Boolean(profile && data && (JSON.stringify(profile) !== JSON.stringify(data) || retentionDraft !== null));
  const retentionError = localizedIntegerRangeError(retentionValue, t('governancePage.onlineRetentionDays'), 1, 3650, t);
  const save = useMutation({
    mutationFn: () => runWrite(() => {
      if (!profile || retentionError) throw new Error(retentionError ?? t('common.notAvailable'));
      return api.updateCompliance({ ...profile, onlineRetentionDays: Number(retentionValue) });
    }),
    onSuccess: async () => {
      setDraft(null);
      setRetentionDraft(null);
      await queryClient.invalidateQueries({ queryKey: ['compliance'] });
    }
  });
  if (isLoading) return <LocalizedLoadingState />;
  if (error) return <LocalizedErrorState error={error} />;
  if (!profile) return <EmptyState title={t('governancePage.noComplianceProfile')} description={t('common.notAvailable')} />;
  return (
    <ContentContainer>
      <Stack spacing={3}>
        <PageHeader title={t('governancePage.compliance')} />
        {writeDisabled ? <LocalizedReadOnlyNotice /> : null}
        <Stack direction="row" spacing={2} sx={{ flexWrap: 'wrap', alignItems: 'flex-start' }}>
          <Stack sx={{ flex: '1 1 620px', minWidth: 0 }}>
            <Card
              title={t('governancePage.policy')}
              action={<StatusChip label={domainLabel(profile.status)} tone={complianceStatusTone(profile.status)} />}
              padding="small"
              footer={<Stack direction="row" spacing={1}>
                <Button onClick={() => save.mutate()} disabled={writeDisabled || !dirty || !!retentionError} loading={save.isPending}>{t('governancePage.savePolicy')}</Button>
                <Button tone="neutral" disabled={!dirty || save.isPending} onClick={() => { setDraft(null); setRetentionDraft(null); }}>{t('common.cancel')}</Button>
              </Stack>}
            >
              <Select label={t('governancePage.preset')} value={profile.preset} disabled={writeDisabled || save.isPending} options={[{ value: 'baseline', label: t('governancePage.baseline') }, { value: 'strict', label: t('governancePage.strict') }, { value: 'custom', label: t('governancePage.custom') }]} onChange={preset => {
                if (canWriteTenant) setDraft({ ...profile, preset });
              }} />
              <Select label={t('governancePage.auditProfile')} value={profile.auditProfile} disabled={writeDisabled || save.isPending} options={[{ value: 'standard', label: t('governancePage.standard') }, { value: 'worm', label: t('governancePage.wORM') }, { value: 'anchored', label: t('governancePage.anchored') }]} onChange={auditProfile => {
                if (canWriteTenant) setDraft({ ...profile, auditProfile });
              }} />
              <FormField label={t('governancePage.onlineRetentionDays')} error={retentionError ?? undefined}>
                <TextInput value={retentionValue} onChange={value => {
                  if (canWriteTenant) setRetentionDraft(value);
                }} inputProps={{ inputMode: 'numeric' }} disabled={writeDisabled || save.isPending} />
              </FormField>
              {retentionError ? <Text color="error">{retentionError}</Text> : null}
              <LocalizedMutationFeedback mutation={save} successMessage={t('governancePage.compliancePolicySaved')} />
            </Card>
          </Stack>
          <Stack sx={{ flex: '0 1 360px', minWidth: 280 }}>
            <Card title={t('common.evidence')} padding="small">
              <DetailList dense items={[
                { label: t('governancePage.auditProfile'), value: domainLabel(profile.auditProfile) },
                { label: t('governancePage.onlineRetentionDays'), value: retentionValue },
                { label: t('common.provider'), value: t('governancePage.providers', { value0: profile.allowedProviders.join(', ') }) },
                { label: t('common.scope'), value: t('governancePage.regions', { value0: profile.allowedRegions.join(', ') }) }
              ]} />
            </Card>
          </Stack>
        </Stack>
      </Stack>
    </ContentContainer>
  );
}
