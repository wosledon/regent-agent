import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Button, Card, ConfirmDialog, ContentContainer, FormField, Grid, MetricCard,
  PageHeader, Select, Stack, StatusChip, Text, TextInput, createUuidV4
} from '@regent/ui-shared';
import { LocalizedDataTable } from '../common/LocalizedDataTable';
import { useTranslation } from 'react-i18next';
import { useTenantFormatting } from '../../hooks/useTenantFormatting';
import { useTenantPermissions } from '../../hooks/useTenantPermissions';
import { LocalizedReadOnlyNotice } from '../common/LocalizedReadOnlyNotice';
import { LocalizedErrorState } from '../common/LocalizedErrorState';
import { LocalizedLoadingState } from '../common/LocalizedLoadingState';
import { LocalizedMutationFeedback } from '../common/LocalizedMutationFeedback';
import { api } from '../../lib/api-client/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { toFiniteNumber } from '../../lib/formatting';
import { localizedCount } from '../../lib/localizedCount';
import { governanceStatusTone } from './governancePresentation';
import { localizedRequiredTextError } from '../../lib/localizedValidation';

export function LifecyclePage() {
  const format = useTenantFormatting();
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const queryClient = useQueryClient();
  const { canWriteTenant, runWrite } = useTenantPermissions();
  const writeDisabled = !canWriteTenant;
  const lifecycle = useQuery({ queryKey: ['lifecycle'], queryFn: api.lifecycle });
  const [resourceType, setResourceType] = useState('Tenant');
  const [resourceId, setResourceId] = useState('');
  const [reason, setReason] = useState('');
  const [holdRef, setHoldRef] = useState('');
  const [holdReason, setHoldReason] = useState('');
  const [authorizedBy, setAuthorizedBy] = useState('Operator');
  const [dataClass, setDataClass] = useState('BusinessRecord');
  const [archivePeriod, setArchivePeriod] = useState('2026-11');
  const [archiveTier, setArchiveTier] = useState('Archive');
  const [recordCount, setRecordCount] = useState('100');
  const [rightsRef, setRightsRef] = useState('');
  const [thirdPartyRights, setThirdPartyRights] = useState('Unknown');
  const [licenseRef, setLicenseRef] = useState('');
  const [license, setLicense] = useState('Apache-2.0');
  const [licenseNoticeRef, setLicenseNoticeRef] = useState('');
  const [licenseSbomRef, setLicenseSbomRef] = useState('');
  const [rightsSourceRef, setRightsSourceRef] = useState('');
  const [contributorAttestation, setContributorAttestation] = useState('');
  const [trademarkAttestation, setTrademarkAttestation] = useState('');
  const [purgeId, setPurgeId] = useState('');
  const [purgeConfirmation, setPurgeConfirmation] = useState('');
  const [pendingAction, setPendingAction] = useState<
    | { kind: 'softDelete' }
    | { kind: 'purge' }
    | { kind: 'releaseHold'; id: string; resourceRef: string }
    | { kind: 'restoreArchive'; id: string; period: string }
    | null
  >(null);
  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['lifecycle'] });
  const rightsError = localizedRequiredTextError(rightsRef, t('governancePage.artifactReference'), t)
    ?? (thirdPartyRights === 'Cleared' ? localizedRequiredTextError(rightsSourceRef, t('common.evidence'), t) : null);
  const licenseError = localizedRequiredTextError(licenseRef, t('governancePage.licenseArtifact'), t)
    ?? localizedRequiredTextError(license, t('governancePage.license'), t)
    ?? localizedRequiredTextError(licenseNoticeRef, t('governancePage.noticeReference'), t)
    ?? localizedRequiredTextError(licenseSbomRef, t('governancePage.sbomReference'), t);

  const softDelete = useMutation({ mutationFn: () => runWrite(() => api.softDelete({ resourceType, resourceId, reason })), onSuccess: async () => { setResourceId(''); setPendingAction(null); await invalidate(); } });
  const restore = useMutation({ mutationFn: (id: string) => runWrite(() => api.restoreDeletion(id)), onSuccess: invalidate });
  const purge = useMutation({ mutationFn: () => runWrite(() => api.purgeDeletion(purgeId, purgeConfirmation)), onSuccess: async () => { setPurgeConfirmation(''); setPendingAction(null); await invalidate(); } });
  const createHold = useMutation({
    mutationFn: () => runWrite(() => api.createLegalHold({
      id: createUuidV4(), resourceRef: holdRef, reason: holdReason,
      authorizedBy, startsAt: new Date().toISOString(), expiresAt: null, status: 'Active'
    })), onSuccess: async () => { setHoldRef(''); setHoldReason(''); await invalidate(); }
  });
  const releaseHold = useMutation({ mutationFn: (id: string) => runWrite(() => api.releaseLegalHold(id)), onSuccess: async () => { setPendingAction(null); await invalidate(); } });
  const createRetention = useMutation({
    mutationFn: () => runWrite(() => api.createRetentionPolicy({
      id: createUuidV4(), dataClass, hotDays: 30, archiveDays: 180,
      coldDays: 365, deleteAfterDays: 730, version: 1
    })), onSuccess: invalidate
  });
  const archive = useMutation({
    mutationFn: () => runWrite(() => api.createArchive(archivePeriod, archiveTier, Number(recordCount))), onSuccess: invalidate
  });
  const restoreArchive = useMutation({ mutationFn: (id: string) => runWrite(() => api.restoreArchive(id)), onSuccess: async () => { setPendingAction(null); await invalidate(); } });
  const softDeleteFeedback = <LocalizedMutationFeedback mutation={softDelete} successMessage={t('governancePage.deletionRequested')} />;
  const purgeFeedback = <LocalizedMutationFeedback mutation={purge} successMessage={t('governancePage.deletionPurged')} />;
  const releaseHoldFeedback = <LocalizedMutationFeedback mutation={releaseHold} successMessage={t('governancePage.legalHoldReleased')} />;
  const restoreArchiveFeedback = <LocalizedMutationFeedback mutation={restoreArchive} successMessage={t('governancePage.archiveRestoreRequested')} />;
  const pendingActionFeedback = pendingAction?.kind === 'softDelete' ? softDeleteFeedback : pendingAction?.kind === 'purge' ? purgeFeedback : pendingAction?.kind === 'releaseHold' ? releaseHoldFeedback : restoreArchiveFeedback;
  const backup = useMutation({ mutationFn: () => runWrite(() => api.createBackup('local', 1440, 60)), onSuccess: invalidate });
  const verifyRestore = useMutation({ mutationFn: (id: string) => runWrite(() => api.verifyRestore(id)), onSuccess: invalidate });
  const recordRights = useMutation({
    mutationFn: () => runWrite(() => api.recordRights({
      id: createUuidV4(), artifactRef: rightsRef, tenantOwnership: 'TenantOwned',
      platformLicense: 'None', thirdPartyRights, sourceRefs: thirdPartyRights === 'Unknown' ? [] : [rightsSourceRef.trim()], publishStatus: 'Blocked'
    })), onSuccess: async () => {
      setRightsRef('');
      setRightsSourceRef('');
      setThirdPartyRights('Unknown');
      await invalidate();
    }
  });
  const recordLicense = useMutation({
    mutationFn: () => runWrite(() => api.recordLicense({
      id: createUuidV4(), artifactRef: licenseRef, license,
      noticeRef: licenseNoticeRef.trim(), sbomRef: licenseSbomRef.trim(),
      contributorConfirmed: contributorAttestation === 'confirmed', trademarkReviewed: trademarkAttestation === 'reviewed', publishStatus: 'Blocked'
    })), onSuccess: async () => {
      setLicenseRef('');
      setLicenseNoticeRef('');
      setLicenseSbomRef('');
      setContributorAttestation('');
      setTrademarkAttestation('');
      await invalidate();
    }
  });

  if (lifecycle.isLoading) return <LocalizedLoadingState />;
  if (lifecycle.error) return <LocalizedErrorState error={lifecycle.error} />;
  const state = lifecycle.data;

  return (
    <ContentContainer>
      <Stack spacing={3}>
        <PageHeader title={t('governancePage.dataLifecycle')} description={t('governancePage.softDeletionLegalHoldRetentionArchivesBackupsAndPublishingRights')} />
        {writeDisabled ? <LocalizedReadOnlyNotice /> : null}
        <Grid columns={4}>
          <MetricCard label={t('governancePage.deletionRequests')} value={state?.deletionRequests?.length ?? 0} icon="lifecycle" />
          <MetricCard label={t('governancePage.legalHolds')} value={state?.legalHolds?.length ?? 0} icon="governance" tone={(state?.legalHolds?.length ?? 0) > 0 ? 'warning' : 'default'} />
          <MetricCard label={t('governancePage.retentionAndArchives')} value={state?.archives?.length ?? 0} icon="database" />
          <MetricCard label={t('governancePage.backupAndRecovery')} value={state?.backups?.length ?? 0} icon="backup" />
        </Grid>
        <Grid columns={2}>
        <Card padding="small" title={t('governancePage.deletionRequests')}>
          <Select label={t('governancePage.resourceType')} value={resourceType} onChange={setResourceType} options={[{ value: 'Tenant', label: t('common.tenant') }, { value: 'Account', label: t('governancePage.account') }]} disabled={writeDisabled} />
          <FormField label={t('governancePage.resourceID')}><TextInput value={resourceId} onChange={setResourceId} placeholder={t('governancePage.tenantGUID')} disabled={writeDisabled} /></FormField>
          <FormField label={t('common.reason')}><TextInput value={reason} onChange={setReason} placeholder={t('governancePage.ownerRequestedDeletion')} disabled={writeDisabled} /></FormField>
          <Button tone="danger" onClick={() => { if (canWriteTenant) setPendingAction({ kind: 'softDelete' }); }} disabled={writeDisabled || !resourceId || !reason} loading={softDelete.isPending}>{t('governancePage.requestSoftDeletion')}</Button>
          {pendingAction?.kind !== 'softDelete' ? softDeleteFeedback : null}
          <LocalizedDataTable density="compact" rows={state?.deletionRequests ?? []} getRowId={row => row.id ?? ''} columns={[
            { id: 'resource', header: t('governancePage.resource'), render: row => t('governancePage.resourceLabel', { type: domainLabel(row.resourceType), id: row.resourceId ?? '' }) },
            { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={governanceStatusTone(row.status)} /> },
            { id: 'restore', header: t('governancePage.restoreUntil'), render: row => format.dateTime(row.restoreUntil) },
            { id: 'actions', header: t('common.actions'), render: row => <Button tone="neutral" size="small" onClick={() => { if (canWriteTenant) restore.mutate(row.id ?? ''); }} disabled={writeDisabled || row.status !== 'SoftDeleted'}>{t('governancePage.restore')}</Button> }
          ]} />
          <LocalizedMutationFeedback mutation={restore} successMessage={t('governancePage.deletionRestored')} />
        </Card>
        <Card padding="small" title={t('governancePage.physicalPurge')}>
          <FormField label={t('governancePage.deletionRequestID')}><TextInput value={purgeId} onChange={setPurgeId} disabled={writeDisabled} /></FormField>
          <FormField label={t('governancePage.confirmation')} hint={t('governancePage.typePURGEAfterTheRestoreWindowExpires')}><TextInput value={purgeConfirmation} onChange={setPurgeConfirmation} disabled={writeDisabled} /></FormField>
          <Button tone="danger" onClick={() => { if (canWriteTenant) setPendingAction({ kind: 'purge' }); }} disabled={writeDisabled || purgeConfirmation !== 'PURGE' || !purgeId} loading={purge.isPending}>{t('governancePage.purgeAndCreateProof')}</Button>
          {pendingAction?.kind !== 'purge' ? purgeFeedback : null}
          <Text variant="caption">{localizedCount(t, format, 'governancePage.deletionProofsRetained', state?.deletionProofs?.length ?? 0)}</Text>
        </Card>
      </Grid>
      <Grid columns={2}>
        <Card padding="small" title={t('governancePage.legalHolds')}>
          <FormField label={t('governancePage.resourceReference')}><TextInput value={holdRef} onChange={setHoldRef} placeholder={t('governancePage.tenantGUIDOr')} disabled={writeDisabled} /></FormField>
          <FormField label={t('common.reason')}><TextInput value={holdReason} onChange={setHoldReason} disabled={writeDisabled} /></FormField>
          <FormField label={t('governancePage.authorizedBy')}><TextInput value={authorizedBy} onChange={setAuthorizedBy} disabled={writeDisabled} /></FormField>
          <Button onClick={() => { if (canWriteTenant) createHold.mutate(); }} disabled={writeDisabled || !holdRef || !holdReason} loading={createHold.isPending}>{t('governancePage.createLegalHold')}</Button>
          <LocalizedMutationFeedback mutation={createHold} successMessage={t('governancePage.legalHoldCreated')} />
          <LocalizedDataTable density="compact" rows={state?.legalHolds ?? []} getRowId={row => row.id ?? ''} columns={[
            { id: 'ref', header: t('common.scope'), render: row => row.resourceRef ?? '' },
            { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={governanceStatusTone(row.status)} /> },
            { id: 'actions', header: t('common.actions'), render: row => <Button tone="neutral" size="small" onClick={() => { if (canWriteTenant) setPendingAction({ kind: 'releaseHold', id: row.id ?? '', resourceRef: row.resourceRef ?? '' }); }} disabled={writeDisabled || row.status !== 'Active'}>{t('common.release')}</Button> }
          ]} />
          {pendingAction?.kind !== 'releaseHold' ? releaseHoldFeedback : null}
        </Card>
        <Card padding="small" title={t('governancePage.retentionAndArchives')}>
          <FormField label={t('governancePage.dataClass')}><TextInput value={dataClass} onChange={setDataClass} disabled={writeDisabled} /></FormField>
          <Button tone="secondary" onClick={() => { if (canWriteTenant) createRetention.mutate(); }} disabled={writeDisabled} loading={createRetention.isPending}>{t('governancePage.createRetentionPolicy')}</Button>
          <LocalizedMutationFeedback mutation={createRetention} successMessage={t('governancePage.retentionPolicyCreated')} />
          <FormField label={t('governancePage.archivePeriod')}><TextInput value={archivePeriod} onChange={setArchivePeriod} disabled={writeDisabled} /></FormField>
          <Select label={t('governancePage.tier')} value={archiveTier} onChange={setArchiveTier} options={[{ value: 'Archive', label: t('common.archive') }, { value: 'Cold', label: t('governancePage.cold') }]} disabled={writeDisabled} />
          <FormField label={t('governancePage.recordCount')}><TextInput value={recordCount} onChange={setRecordCount} inputProps={{ inputMode: 'numeric' }} disabled={writeDisabled} /></FormField>
          <Button onClick={() => { if (canWriteTenant) archive.mutate(); }} disabled={writeDisabled} loading={archive.isPending}>{t('governancePage.createArchiveManifest')}</Button>
          <LocalizedMutationFeedback mutation={archive} successMessage={t('governancePage.archiveCreated')} />
          <LocalizedDataTable density="compact" rows={state?.archives ?? []} getRowId={row => row.id ?? ''} columns={[
            { id: 'period', header: t('governancePage.period'), render: row => row.period ?? '' },
            { id: 'tier', header: t('governancePage.tier'), render: row => domainLabel(row.tier) },
            { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={governanceStatusTone(row.status)} /> },
            { id: 'actions', header: t('common.actions'), render: row => <Button tone="neutral" size="small" onClick={() => { if (canWriteTenant) setPendingAction({ kind: 'restoreArchive', id: row.id ?? '', period: row.period ?? '' }); }} disabled={writeDisabled || row.status === 'Restored'}>{t('governancePage.verifyRestore')}</Button> }
          ]} />
          {pendingAction?.kind !== 'restoreArchive' ? restoreArchiveFeedback : null}
        </Card>
      </Grid>
      <Grid columns={2}>
        <Card padding="small" title={t('governancePage.backupAndRecovery')}>
          <Button onClick={() => { if (canWriteTenant) backup.mutate(); }} disabled={writeDisabled} loading={backup.isPending}>{t('governancePage.createLocalBackupManifest')}</Button>
          <LocalizedMutationFeedback mutation={backup} successMessage={t('governancePage.backupManifestCreated')} />
          <LocalizedDataTable density="compact" rows={state?.backups ?? []} getRowId={row => row.id ?? ''} columns={[
            { id: 'profile', header: t('governancePage.profile'), render: row => row.profile ?? '' },
            { id: 'rpo', header: t('governancePage.rPO'), render: row => t('governancePage.minutes', { value0: format.number(toFiniteNumber(row.rpoMinutes)) }) },
            { id: 'rto', header: t('governancePage.rTO'), render: row => t('governancePage.minutes', { value0: format.number(toFiniteNumber(row.rtoMinutes)) }) },
            { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={governanceStatusTone(row.status)} /> },
            { id: 'actions', header: t('common.actions'), render: row => <Button tone="neutral" size="small" onClick={() => { if (canWriteTenant) verifyRestore.mutate(row.id ?? ''); }} disabled={writeDisabled || row.restoreVerified}>{t('governancePage.verifyRestore')}</Button> }
          ]} />
          <LocalizedMutationFeedback mutation={verifyRestore} successMessage={t('governancePage.restoreVerified')} />
        </Card>
        <Card padding="small" title={t('governancePage.rightsAndLicenseGates')}>
          <FormField label={t('governancePage.artifactReference')}><TextInput value={rightsRef} onChange={setRightsRef} disabled={writeDisabled} /></FormField>
          <Select label={t('governancePage.thirdPartyRights')} value={thirdPartyRights} onChange={setThirdPartyRights} options={[{ value: 'Unknown', label: t('common.unknown') }, { value: 'Cleared', label: t('governancePage.cleared') }]} disabled={writeDisabled} />
          {thirdPartyRights === 'Cleared' ? <FormField label={t('common.evidence')}><TextInput value={rightsSourceRef} onChange={setRightsSourceRef} disabled={writeDisabled} /></FormField> : null}
          <Button tone="secondary" onClick={() => { if (canWriteTenant) recordRights.mutate(); }} disabled={writeDisabled || !!rightsError || recordRights.isPending} loading={recordRights.isPending}>{t('governancePage.recordRights')}</Button>
          {rightsError ? <Text color="error">{rightsError}</Text> : null}
          <LocalizedMutationFeedback mutation={recordRights} successMessage={t('governancePage.rightsRecorded')} />
          <FormField label={t('governancePage.licenseArtifact')}><TextInput value={licenseRef} onChange={setLicenseRef} disabled={writeDisabled} /></FormField>
          <FormField label={t('governancePage.license')}><TextInput value={license} onChange={setLicense} disabled={writeDisabled} /></FormField>
          <FormField label={t('governancePage.noticeReference')}><TextInput value={licenseNoticeRef} onChange={setLicenseNoticeRef} disabled={writeDisabled} /></FormField>
          <FormField label={t('governancePage.sbomReference')}><TextInput value={licenseSbomRef} onChange={setLicenseSbomRef} disabled={writeDisabled} /></FormField>
          <Select label={t('governancePage.contributorAttestation')} value={contributorAttestation} onChange={setContributorAttestation} options={[
            { value: '', label: t('governancePage.notAttested') },
            { value: 'confirmed', label: t('governancePage.iConfirmContributorRightsForThisArtifact') }
          ]} disabled={writeDisabled} />
          <Select label={t('governancePage.trademarkAttestation')} value={trademarkAttestation} onChange={setTrademarkAttestation} options={[
            { value: '', label: t('governancePage.notReviewed') },
            { value: 'reviewed', label: t('governancePage.iCompletedTheTrademarkReview') }
          ]} disabled={writeDisabled} />
          <Button onClick={() => { if (canWriteTenant) recordLicense.mutate(); }} disabled={writeDisabled || !!licenseError || contributorAttestation !== 'confirmed' || trademarkAttestation !== 'reviewed' || recordLicense.isPending} loading={recordLicense.isPending}>{t('governancePage.recordLicense')}</Button>
          {licenseError ? <Text color="error">{licenseError}</Text> : null}
          <LocalizedMutationFeedback mutation={recordLicense} successMessage={t('governancePage.licenseAndAttestationsRecorded')} />
          <LocalizedDataTable density="compact" rows={state?.rights ?? []} getRowId={row => row.id ?? ''} columns={[
            { id: 'artifact', header: t('governancePage.artifact'), render: row => row.artifactRef ?? '' },
            { id: 'rights', header: t('governancePage.thirdParty'), render: row => domainLabel(row.thirdPartyRights) },
            { id: 'status', header: t('common.publish'), render: row => <StatusChip label={domainLabel(row.publishStatus)} tone={row.publishStatus === 'Eligible' ? 'success' : 'error'} /> }
          ]} />
        </Card>
        </Grid>
        <ConfirmDialog
          open={canWriteTenant && pendingAction !== null}
          title={pendingAction?.kind === 'softDelete' ? t('governancePage.requestSoftDeletion') : pendingAction?.kind === 'purge' ? t('governancePage.purgeAndCreateProof') : pendingAction?.kind === 'releaseHold' ? t('common.release') : t('governancePage.verifyRestore')}
          description={pendingAction?.kind === 'softDelete' ? `${resourceType}: ${resourceId}\n${reason}` : pendingAction?.kind === 'purge' ? purgeId : pendingAction?.kind === 'releaseHold' ? pendingAction.resourceRef : pendingAction?.period}
          confirmLabel={pendingAction?.kind === 'softDelete' ? t('governancePage.requestSoftDeletion') : pendingAction?.kind === 'purge' ? t('governancePage.purgeAndCreateProof') : pendingAction?.kind === 'releaseHold' ? t('common.release') : t('governancePage.verifyRestore')}
          cancelLabel={t('common.cancel')}
          tone="danger"
          loading={pendingAction?.kind === 'softDelete' ? softDelete.isPending : pendingAction?.kind === 'purge' ? purge.isPending : pendingAction?.kind === 'releaseHold' ? releaseHold.isPending : restoreArchive.isPending}
          requireText={pendingAction?.kind === 'purge' ? 'PURGE' : pendingAction?.kind === 'softDelete' ? resourceId : undefined}
          requireTextLabel={pendingAction?.kind === 'purge' ? t('common.typeToConfirm', { value: 'PURGE' }) : pendingAction?.kind === 'softDelete' ? t('common.typeToConfirm', { value: resourceId }) : undefined}
          onConfirm={() => {
            if (!canWriteTenant || !pendingAction) return;
            if (pendingAction.kind === 'softDelete') softDelete.mutate();
            else if (pendingAction.kind === 'purge') purge.mutate();
            else if (pendingAction.kind === 'releaseHold') releaseHold.mutate(pendingAction.id);
            else restoreArchive.mutate(pendingAction.id);
          }}
          onClose={() => { if (!softDelete.isPending && !purge.isPending && !releaseHold.isPending && !restoreArchive.isPending) setPendingAction(null); }}
        >
          {pendingActionFeedback}
        </ConfirmDialog>
      </Stack>
    </ContentContainer>
  );
}
