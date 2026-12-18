import { useDeferredValue, useMemo, useRef, useState } from 'react';
import { useMutation, useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { Button, Card, ConfirmDialog, FormField, Grid, ScrollRegion, Select, Stack, StatusChip, Text, TextInput } from '@regent/ui-shared';
import { api, createWriteIntent, type BackupProfile, type BackupProfileValidationIssue, type WriteIntent } from '../../lib/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { localizedOpsErrorMessage } from '../../lib/errorMessages';
import { useOpsFormatter } from '../../lib/formatting';
import { profileComponentTokens } from './backupPresentation';

interface BackupProfileFormProps {
  operatorId: string;
  profile: BackupProfile;
  canWrite: boolean;
  isMobile: boolean;
  onSaved: (profile: BackupProfile) => Promise<void>;
}

interface ProfileSaveInput {
  profile: BackupProfile;
  reason: string;
  intent: WriteIntent;
}

interface ToggleInput {
  sourceProfile: BackupProfile;
  candidate: BackupProfile;
  reason: string;
}

function completeProfile(profile: BackupProfile): BackupProfile {
  return { ...profile, components: profileComponentTokens(profile).join(',') };
}

function sameProfile(left: BackupProfile, right: BackupProfile): boolean {
  return left.id === right.id
    && left.deploymentId === right.deploymentId
    && left.enabled === right.enabled
    && left.components === right.components
    && left.retentionDays === right.retentionDays
    && left.postgresFull === right.postgresFull
    && left.postgresPitr === right.postgresPitr
    && left.rustFs === right.rustFs
    && left.keyVault === right.keyVault
    && left.offsite === right.offsite
    && left.restoreDrills === right.restoreDrills
    && left.schedule === right.schedule
    && left.targetRef === right.targetRef
    && left.version === right.version;
}

function validationResource(issue: BackupProfileValidationIssue): string {
  const resources: Record<string, string> = {
    ENABLED_WITHOUT_COMPONENTS: 'backupsPage.validation.enabledWithoutComponents',
    PITR_WITHOUT_FULL: 'backupsPage.validation.pitrWithoutFull',
    OFFSITE_WITHOUT_LOCAL_COMPONENT: 'backupsPage.validation.offsiteWithoutLocalComponent',
    OFFSITE_WITHOUT_TARGET: 'backupsPage.validation.offsiteWithoutTarget',
    DRILLS_WITHOUT_COMPONENTS: 'backupsPage.validation.drillsWithoutComponents',
    INVALID_SCHEDULE: 'backupsPage.validation.invalidSchedule',
    INVALID_RETENTION: 'backupsPage.validation.invalidRetention',
    COMPONENT_FLAG_MISMATCH: 'backupsPage.validation.componentFlagMismatch',
    INVALID_PROFILE_ID: 'backupsPage.validation.invalidProfileId',
    INVALID_DEPLOYMENT_ID: 'backupsPage.validation.invalidDeploymentId'
  };
  return resources[issue.code] ?? 'backupsPage.validation.unknown';
}

function BackupProfileValidationIssues({ issues }: { issues: readonly BackupProfileValidationIssue[] }) {
  const { t } = useTranslation();
  return <Stack spacing={0.5}>
    {issues.map((issue, index) => <Text key={`${issue.code}-${issue.field}-${index}`} color="error" variant="caption">{t(validationResource(issue))}</Text>)}
  </Stack>;
}

export function BackupProfileForm({ operatorId, profile, canWrite, isMobile, onSaved }: BackupProfileFormProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useOpsFormatter();
  const loadedProfile = useMemo(() => completeProfile(profile), [profile]);
  const [baseProfile, setBaseProfile] = useState(loadedProfile);
  const [draft, setDraft] = useState(loadedProfile);
  const [reason, setReason] = useState('');
  const [toggle, setToggle] = useState<ToggleInput | null>(null);
  const [toggleReasonError, setToggleReasonError] = useState(false);
  const saveIntent = useRef<{ key: string; intent: WriteIntent } | null>(null);
  const toggleIntent = useRef<{ key: string; intent: WriteIntent } | null>(null);
  const deferredDraft = useDeferredValue(draft);
  const dirty = !sameProfile(draft, baseProfile);
  const profileStale = dirty && !sameProfile(baseProfile, loadedProfile);
  const visibleDraft = dirty ? draft : loadedProfile;

  const validationCurrent = sameProfile(deferredDraft, draft);
  const validation = useQuery({
    queryKey: ['ops', operatorId, 'backup-profile-validation', loadedProfile.id, deferredDraft],
    queryFn: context => api.validateBackupProfile(deferredDraft, context),
    enabled: canWrite && dirty && !profileStale,
    retry: false
  });
  const toggleProfile = useMemo(() => completeProfile({ ...loadedProfile, enabled: !loadedProfile.enabled }), [loadedProfile]);
  const toggleStale = Boolean(toggle && !sameProfile(toggle.sourceProfile, loadedProfile));
  const activeToggle = toggle && !toggleStale ? toggle : null;
  const toggleCandidate = activeToggle?.candidate ?? toggleProfile;
  const toggleValidation = useQuery({
    queryKey: ['ops', operatorId, 'backup-profile-toggle-validation', toggleCandidate.id, toggleCandidate],
    queryFn: context => api.validateBackupProfile(toggleCandidate, context),
    enabled: canWrite && !profileStale,
    retry: false
  });
  const save = useMutation({
    mutationFn: ({ profile: nextProfile, reason: changeReason, intent }: ProfileSaveInput) =>
      api.saveBackupProfile(nextProfile, nextProfile.version ?? 1, changeReason.trim(), { idempotencyKey: intent.idempotencyKey }),
    onSuccess: async updated => {
      const savedProfile = completeProfile(updated);
      saveIntent.current = null;
      toggleIntent.current = null;
      setBaseProfile(savedProfile);
      setDraft(savedProfile);
      setReason('');
      setToggle(null);
      setToggleReasonError(false);
      await onSaved(updated);
    }
  });
  const validationReady = !dirty || (validationCurrent && !validation.isFetching && !validation.error && validation.data?.valid === true);
  const toggleValidationReady = !toggleValidation.isFetching && !toggleValidation.error && toggleValidation.data?.valid === true;
  const canSave = canWrite && !profileStale && dirty && Boolean(reason.trim()) && validationReady && !save.isPending;
  const canToggle = canWrite && !profileStale && toggleValidationReady && !save.isPending;
  const booleanOptions = [
    { value: 'true', label: t('backupsPage.enabledValue') },
    { value: 'false', label: t('backupsPage.disabledValue') }
  ] as const;
  const scheduleOptions = [
    { value: 'daily', label: t('backupsPage.scheduleDaily') },
    { value: 'weekly', label: t('backupsPage.scheduleWeekly') },
    { value: 'monthly', label: t('backupsPage.scheduleMonthly') },
    { value: 'quarterly', label: t('backupsPage.scheduleQuarterly') }
  ] as const;
  const flagFields = [
    { key: 'postgresFull', label: t('backupsPage.postgresFull') },
    { key: 'postgresPitr', label: t('backupsPage.postgresPitr') },
    { key: 'rustFs', label: t('backupsPage.rustFs') },
    { key: 'keyVault', label: t('backupsPage.keyVault') },
    { key: 'offsite', label: t('backupsPage.offsite') },
    { key: 'restoreDrills', label: t('backupsPage.restoreDrills') }
  ] as const;
  const updateDraft = (patch: Partial<BackupProfile>) => {
    const current = dirty ? draft : loadedProfile;
    if (!sameProfile(baseProfile, loadedProfile)) setBaseProfile(loadedProfile);
    setDraft({ ...current, ...patch, components: profileComponentTokens({ ...current, ...patch }).join(',') });
  };
  const submitSave = () => {
    if (!canSave) return;
    const changeReason = reason.trim();
    const key = JSON.stringify([draft, changeReason]);
    if (!saveIntent.current || saveIntent.current.key !== key) saveIntent.current = { key, intent: createWriteIntent() };
    save.mutate({ profile: draft, reason: changeReason, intent: saveIntent.current.intent });
  };
  const openToggle = () => {
    if (!canToggle) return;
    save.reset();
    toggleIntent.current = null;
    setToggleReasonError(false);
    setToggle({ sourceProfile: loadedProfile, candidate: toggleProfile, reason: '' });
  };
  const confirmToggle = () => {
    if (!activeToggle || !canToggle || !sameProfile(activeToggle.sourceProfile, loadedProfile)) return;
    const changeReason = activeToggle.reason.trim();
    if (!changeReason) { setToggleReasonError(true); return; }
    const key = JSON.stringify([activeToggle.candidate, changeReason]);
    const intent = toggleIntent.current?.key === key ? toggleIntent.current.intent : createWriteIntent();
    toggleIntent.current = { key, intent };
    save.mutate({ profile: activeToggle.candidate, reason: changeReason, intent });
  };
  const reloadProfile = () => {
    saveIntent.current = null;
    toggleIntent.current = null;
    save.reset();
    setBaseProfile(loadedProfile);
    setDraft(loadedProfile);
    setReason('');
    setToggle(null);
    setToggleReasonError(false);
  };

  const fieldsDisabled = !canWrite || save.isPending || profileStale;
  const visibleComponents = profileComponentTokens(visibleDraft).map(component => domainLabel(component));

  return <Card title={t('backupsPage.profileTitle')} description={t('backupsPage.profileDescription')}>
    <ScrollRegion maxHeight={isMobile ? 400 : 460} label={t('backupsPage.profileTitle')}>
    <Grid columns={2}>
      <FormField label={t('backupsPage.profileId')}><TextInput value={visibleDraft.id} disabled inputProps={{ 'aria-label': t('backupsPage.profileId') }} /></FormField>
      <FormField label={t('backupsPage.deploymentId')}><TextInput value={visibleDraft.deploymentId} disabled inputProps={{ 'aria-label': t('backupsPage.deploymentId') }} /></FormField>
      <FormField label={t('backupsPage.profileEnabled')} hint={t('backupsPage.profileEnabledHint')}><Select label={t('backupsPage.profileEnabled')} value={String(loadedProfile.enabled)} options={booleanOptions} onChange={() => undefined} disabled /></FormField>
      <FormField label={t('backupsPage.profileVersion')}><TextInput value={String(visibleDraft.version)} disabled inputProps={{ 'aria-label': t('backupsPage.profileVersion') }} /></FormField>
      {flagFields.map(field => <FormField key={field.key} label={field.label}><Select label={field.label} value={String(Boolean(visibleDraft[field.key]))} options={booleanOptions} onChange={value => updateDraft({ [field.key]: value === 'true' })} disabled={fieldsDisabled} /></FormField>)}
      <FormField label={t('backupsPage.retentionDays')}><TextInput value={String(visibleDraft.retentionDays)} onChange={value => updateDraft({ retentionDays: Number(value) })} disabled={fieldsDisabled} inputProps={{ inputMode: 'numeric', min: 1, max: 3650, 'aria-label': t('backupsPage.retentionDays') }} /></FormField>
      <FormField label={t('backupsPage.schedule')}><Select label={t('backupsPage.schedule')} value={visibleDraft.schedule ?? 'daily'} options={scheduleOptions} onChange={value => updateDraft({ schedule: value })} disabled={fieldsDisabled} /></FormField>
      <FormField label={t('backupsPage.targetRef')}><TextInput value={visibleDraft.targetRef ?? ''} onChange={value => updateDraft({ targetRef: value })} disabled={fieldsDisabled} inputProps={{ 'aria-label': t('backupsPage.targetRef') }} /></FormField>
      <FormField label={t('backupsPage.components')}><TextInput value={visibleComponents.length ? format.list(visibleComponents) : ''} disabled inputProps={{ 'aria-label': t('backupsPage.components') }} /></FormField>
    </Grid>
    <FormField label={t('backupsPage.changeReason')} hint={t('backupsPage.changeReasonHint')} required>
      <TextInput value={reason} onChange={setReason} disabled={fieldsDisabled} multiline minRows={2} inputProps={{ maxLength: 500, 'aria-label': t('backupsPage.changeReason') }} />
    </FormField>
    </ScrollRegion>
    {profileStale ? <Text color="error" variant="caption">{t('backupsPage.profileStale')}</Text> : null}
    {dirty && validation.data ? <BackupProfileValidationIssues issues={validation.data.issues} /> : null}
    {validation.error ? <Text color="error" variant="caption">{localizedOpsErrorMessage(validation.error, t)}</Text> : null}
    {save.error ? <Text color="error" variant="caption">{localizedOpsErrorMessage(save.error, t)}</Text> : null}
    {save.isSuccess ? <StatusChip label={t('backupsPage.profileUpdated')} tone="success" /> : null}
    {canWrite ? <Stack spacing={1}>
      {toggleValidation.error ? <Text color="error" variant="caption">{localizedOpsErrorMessage(toggleValidation.error, t)}</Text> : null}
      {toggleValidation.data?.valid === false ? <BackupProfileValidationIssues issues={toggleValidation.data.issues} /> : null}
      <Stack direction={isMobile ? 'column' : 'row'} spacing={1} wrap={!isMobile} alignItems={isMobile ? 'stretch' : 'center'}>
        <Button onClick={submitSave} disabled={!canSave} loading={save.isPending} fullWidth={isMobile}>{t('backupsPage.saveProfile')}</Button>
        <Button tone="neutral" onClick={reloadProfile} disabled={(!dirty && !profileStale) || save.isPending} fullWidth={isMobile}>{t(profileStale ? 'backupsPage.reloadProfile' : 'backupsPage.resetProfile')}</Button>
        <Button tone={loadedProfile.enabled ? 'danger' : 'secondary'} onClick={openToggle} disabled={!canToggle} fullWidth={isMobile}>{loadedProfile.enabled ? t('backupsPage.disable') : t('backupsPage.enable')}</Button>
      </Stack>
    </Stack> : null}
    <ConfirmDialog open={Boolean(activeToggle)} title={activeToggle?.candidate.enabled ? t('backupsPage.enable') : t('backupsPage.disable')}
      description={activeToggle ? <>
        <span>{t(activeToggle.candidate.enabled ? 'backupsPage.confirmEnable' : 'backupsPage.confirmDisable', { profile: activeToggle.candidate.id, deployment: activeToggle.candidate.deploymentId })}</span>
        {dirty ? <><br /><span>{t('backupsPage.toggleDraftIgnored')}</span></> : null}
      </> : undefined}
      confirmLabel={activeToggle?.candidate.enabled ? t('backupsPage.enable') : t('backupsPage.disable')} cancelLabel={t('common.cancel')} tone={activeToggle?.candidate.enabled ? 'primary' : 'danger'} loading={save.isPending}
      onClose={() => { if (!save.isPending) { toggleIntent.current = null; setToggle(null); setToggleReasonError(false); } }} onConfirm={confirmToggle}>
      <FormField label={t('backupsPage.changeReason')} error={toggleReasonError && !activeToggle?.reason.trim() ? t('backupsPage.reasonRequired') : undefined} required>
        <TextInput value={activeToggle?.reason ?? ''} onChange={value => { setToggleReasonError(false); setToggle(current => current ? { ...current, reason: value } : current); }} disabled={save.isPending} multiline minRows={2} inputProps={{ maxLength: 500, 'aria-label': t('backupsPage.changeReason') }} />
      </FormField>
      {save.error ? <Text color="error" variant="caption">{localizedOpsErrorMessage(save.error, t)}</Text> : null}
    </ConfirmDialog>
  </Card>;
}
