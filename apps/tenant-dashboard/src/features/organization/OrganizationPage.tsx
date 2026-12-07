import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Button, Card, ConfirmDialog, ContentContainer, FormField, Grid, MetricCard,
  PageHeader, SectionHeader, SegmentedControl, Select, Stack, StatusChip, Text, TextInput, createUuidV4,
  type ChipTone
} from '@regent/ui-shared';
import { LocalizedDataTable } from '../common/LocalizedDataTable';
import { useTranslation } from 'react-i18next';
import { LocalizedErrorState } from '../common/LocalizedErrorState';
import { LocalizedLoadingState } from '../common/LocalizedLoadingState';
import { LocalizedMutationFeedback } from '../common/LocalizedMutationFeedback';
import { LocalizedReadOnlyNotice } from '../common/LocalizedReadOnlyNotice';
import { WorkspaceTabs } from '../common/WorkspaceTabs';
import { canAccessTenantSection } from '../../app/accessPolicy';
import { api } from '../../lib/api-client/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { useTenantFormatting } from '../../hooks/useTenantFormatting';
import { toFiniteNumber } from '../../lib/formatting';
import { localizedCount } from '../../lib/localizedCount';
import { useTenantPermissions } from '../../hooks/useTenantPermissions';

const positionTone: Record<string, ChipTone> = {
  Open: 'success',
  Filled: 'info',
  Frozen: 'warning',
  Closed: 'neutral'
};

export function OrganizationPage() {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useTenantFormatting();
  const queryClient = useQueryClient();
  const { access, canWriteTenant, canDecideApproval, runWrite } = useTenantPermissions();
  const canAccessOrganization = access.authenticated && !access.restricted && access.sessionDataValid && access.capabilityDataValid;
  const canRehire = canDecideApproval('hiring.rehire');
  const memberRequiredMessage = t('access.permissionDenied.description');
  const rehireRequiredMessage = t('organizationPage.rehireApprovalRequired');
  const runMember = <T,>(action: () => T): T => {
    if (!canAccessOrganization) throw new Error(memberRequiredMessage);
    return action();
  };
  const runRehire = <T,>(action: () => T): T => {
    if (!canRehire) throw new Error(rehireRequiredMessage);
    return action();
  };
  const charter = useQuery({ queryKey: ['charter'], queryFn: api.charter });
  const charterTemplates = useQuery({ queryKey: ['charter-templates'], queryFn: api.charterTemplates });
  const positions = useQuery({ queryKey: ['positions'], queryFn: api.positions });
  const employees = useQuery({ queryKey: ['employees'], queryFn: api.employees });
  const tenants = useQuery({ queryKey: ['tenants'], queryFn: api.tenants });
  const [view, setView] = useState<'charter' | 'positions' | 'rehire'>('charter');
  const [positionName, setPositionName] = useState('');
  const [responsibilities, setResponsibilities] = useState('');
  const [capabilities, setCapabilities] = useState('');
  const [budget, setBudget] = useState('100000');
  const [candidateName, setCandidateName] = useState('');
  const [candidatePosition, setCandidatePosition] = useState('');
  const [candidateModel, setCandidateModel] = useState('local-cheap-v1');
  const [candidateJobDescription, setCandidateJobDescription] = useState('');
  const [tenantName, setTenantName] = useState('');
  const [companyName, setCompanyName] = useState('');
  const [charterDraft, setCharterDraft] = useState<Awaited<ReturnType<typeof api.charter>> | null>(null);
  const [charterTemplate, setCharterTemplate] = useState('baseline');
  const [mergeSource, setMergeSource] = useState('');
  const [mergeTarget, setMergeTarget] = useState('');
  const [splitId, setSplitId] = useState('');
  const [splitName, setSplitName] = useState('');
  const [splitResponsibilities, setSplitResponsibilities] = useState('');
  const [rehireEmployeeId, setRehireEmployeeId] = useState('');
  const [rehirePositionId, setRehirePositionId] = useState('');
  const [rehireApprovalId, setRehireApprovalId] = useState('');
  const [pendingAction, setPendingAction] = useState<
    | { kind: 'closePosition'; id: string; name: string }
    | { kind: 'mergePositions' }
    | { kind: 'rehire' }
    | null
  >(null);

  const refresh = () => Promise.all([
    queryClient.invalidateQueries({ queryKey: ['charter'] }),
    queryClient.invalidateQueries({ queryKey: ['positions'] }),
    queryClient.invalidateQueries({ queryKey: ['employees'] }),
    queryClient.invalidateQueries({ queryKey: ['tenants'] })
  ]);
  const start = useMutation({ mutationFn: () => runWrite(() => api.startCompany()), onSuccess: refresh });
  const saveCharter = useMutation({
    mutationFn: () => runWrite(() => api.updateCharter(charterDraft ?? charter.data!)),
    onSuccess: async () => { setCharterDraft(null); await refresh(); }
  });
  const createPosition = useMutation({
    mutationFn: () => runWrite(() => api.createPosition({
      id: createUuidV4(), name: positionName, responsibilities,
      capabilities: capabilities.split(',').map(value => value.trim()).filter(Boolean),
      budgetMinor: Number(budget), parentPositionId: null, status: 'Open', version: 1
    })),
    onSuccess: async () => { setPositionName(''); await refresh(); }
  });
  const setPositionStatus = useMutation({ mutationFn: ({ id, status }: { id: string; status: string }) => runWrite(() => api.setPositionStatus(id, status)), onSuccess: async () => { setPendingAction(null); await refresh(); } });
  const mergePositions = useMutation({ mutationFn: () => runWrite(() => api.mergePositions(mergeSource, mergeTarget)), onSuccess: async () => { setMergeSource(''); setMergeTarget(''); setPendingAction(null); await refresh(); } });
  const splitPosition = useMutation({ mutationFn: () => runWrite(() => api.splitPosition(splitId, splitName, splitResponsibilities)), onSuccess: async () => { setSplitName(''); setSplitResponsibilities(''); await refresh(); } });
  const createCandidate = useMutation({
    mutationFn: () => runWrite(() => api.createCandidate({ positionId: candidatePosition, displayName: candidateName, modelVersion: candidateModel, jobDescription: candidateJobDescription })),
    onSuccess: async () => { setCandidateName(''); setCandidateJobDescription(''); await refresh(); }
  });
  const rehire = useMutation({ mutationFn: () => runRehire(() => api.rehireEmployee(rehireEmployeeId, rehirePositionId, rehireApprovalId)), onSuccess: async () => { setRehireApprovalId(''); setPendingAction(null); await refresh(); } });
  const setPositionStatusFeedback = <LocalizedMutationFeedback mutation={setPositionStatus} successMessage={t('organizationPage.positionStatusUpdated')} />;
  const mergePositionsFeedback = <LocalizedMutationFeedback mutation={mergePositions} successMessage={t('organizationPage.positionsMerged')} />;
  const rehireFeedback = <LocalizedMutationFeedback mutation={rehire} successMessage={t('organizationPage.employeeRehired')} />;
  const pendingActionFeedback = pendingAction?.kind === 'closePosition' ? setPositionStatusFeedback : pendingAction?.kind === 'mergePositions' ? mergePositionsFeedback : rehireFeedback;
  const createTenant = useMutation({
    mutationFn: () => runMember(() => api.createTenant({ name: tenantName, companyName })),
    onSuccess: async () => { setTenantName(''); setCompanyName(''); await refresh(); }
  });

  if (charter.isLoading || positions.isLoading || employees.isLoading || tenants.isLoading) return <LocalizedLoadingState />;
  if (charter.error || positions.error || employees.error || tenants.error)
    return <LocalizedErrorState error={(charter.error ?? positions.error ?? employees.error ?? tenants.error)} />;

  return (
    <ContentContainer>
      <Stack spacing={3}>
        <PageHeader
          title={t('organizationPage.organization')}
          description={t('organizationPage.charterPositionsEmployeesAndTenantOwnership')}
          meta={<>
            <StatusChip label={t('organizationPage.versionLabel', { version: format.number(toFiniteNumber(charter.data?.version)) })} tone="info" />
            <StatusChip label={localizedCount(t, format, 'organizationPage.employeesInTheCurrentTenant', employees.data?.length ?? 0)} tone="neutral" />
            <StatusChip label={t('organizationPage.positions')} tone="neutral" />
          </>}
        />
        <WorkspaceTabs
          value="manage"
          ariaLabel={t('organizationPage.pageTabs')}
          items={[
            { value: 'people', label: t('organizationPage.people'), path: '/organization' },
            ...(canAccessTenantSection(access, 'organizationManage') ? [{ value: 'manage', label: t('organizationPage.charterAndPositions'), path: '/organization/manage' }] : [])
          ]}
        />
        <Grid columns={4}>
          <MetricCard
            label={t('organizationPage.companyCharter')}
            value={t('organizationPage.versionLabel', { version: format.number(toFiniteNumber(charter.data?.version)) })}
            hint={charter.data?.mission}
            icon="governance"
          />
          <MetricCard
            label={t('collaborationPage.employees')}
            value={format.number(employees.data?.length ?? 0)}
            hint={t('collaborationPage.activeOrganizationMembers')}
            icon="people"
          />
          <MetricCard
            label={t('organizationPage.positions')}
            value={format.number(positions.data?.length ?? 0)}
            hint={t('organizationPage.positionLifecycle')}
            icon="organization"
          />
          <MetricCard
            label={t('common.tenant')}
            value={format.number(tenants.data?.length ?? 0)}
            hint={t('organizationPage.createTenant')}
            icon="tenants"
          />
        </Grid>
        {!canWriteTenant ? <LocalizedReadOnlyNotice description={t('organizationPage.tenantWriteRequired')} /> : null}
        <SegmentedControl
          value={view}
          onChange={setView}
          ariaLabel={t('organizationPage.workspaceSections')}
          options={[
            { value: 'charter', label: t('organizationPage.charterAndTenants') },
            { value: 'positions', label: t('organizationPage.positionsAndHiring') },
            { value: 'rehire', label: t('organizationPage.rehireWithBossApproval') }
          ]}
        />
        {view === 'charter' ? (
        <Grid columns={2}>
          <Card
            title={t('organizationPage.companyCharter')}
            headingLevel="h2"
            action={<StatusChip label={t('organizationPage.versionLabel', { version: format.number(toFiniteNumber(charter.data?.version)) })} tone="info" />}
          >
            <FormField label={t('organizationPage.mission')}>
              <TextInput value={charterDraft?.mission ?? charter.data?.mission ?? ''} onChange={mission => setCharterDraft({ ...(charterDraft ?? charter.data!), mission })} multiline minRows={3} disabled={!canWriteTenant || saveCharter.isPending} />
            </FormField>
            <FormField label={t('organizationPage.constraintsCommaSeparated')}>
              <TextInput value={(charterDraft?.constraints ?? charter.data?.constraints ?? []).join(', ')} onChange={value => setCharterDraft({ ...(charterDraft ?? charter.data!), constraints: value.split(',').map(item => item.trim()).filter(Boolean) })} disabled={!canWriteTenant || saveCharter.isPending} />
            </FormField>
            <Grid columns={2}>
              <FormField label={t('organizationPage.monthlyBudget')}>
                <TextInput value={String(charterDraft?.monthlyBudgetMinor ?? charter.data?.monthlyBudgetMinor ?? 0)} onChange={value => setCharterDraft({ ...(charterDraft ?? charter.data!), monthlyBudgetMinor: Number(value) })} inputProps={{ inputMode: 'numeric' }} disabled={!canWriteTenant || saveCharter.isPending} />
              </FormField>
              <FormField label={t('common.currency')}>
                <TextInput value={charterDraft?.currency ?? charter.data?.currency ?? 'CNY'} onChange={currency => setCharterDraft({ ...(charterDraft ?? charter.data!), currency })} disabled={!canWriteTenant || saveCharter.isPending} />
              </FormField>
            </Grid>
            {charterTemplates.isLoading ? <LocalizedLoadingState label={t('organizationPage.loadingCharterTemplates')} />
              : charterTemplates.error ? <LocalizedErrorState error={charterTemplates.error} onRetry={() => void charterTemplates.refetch()} />
                : <Stack direction="row" wrap spacing={1.5} alignItems="center">
                  <Stack sx={{ flex: '1 1 220px' }}>
                    <Select label={t('organizationPage.charterTemplate')} value={charterTemplate} onChange={setCharterTemplate} options={(charterTemplates.data ?? []).map(template => ({ value: template.id ?? '', label: template.name ?? '' }))} disabled={!canWriteTenant} />
                  </Stack>
                  <Button tone="secondary" disabled={!canWriteTenant || !charterTemplates.data?.some(template => template.id === charterTemplate)} onClick={() => { if (canWriteTenant) setCharterDraft(charterTemplates.data?.find(template => template.id === charterTemplate)?.charter ?? null); }}>{t('organizationPage.applyTemplate')}</Button>
                </Stack>}
            <Stack direction="row" wrap spacing={1.5} alignItems="center">
              <Button onClick={() => { if (canWriteTenant) saveCharter.mutate(); }} disabled={!canWriteTenant || !charter.data || saveCharter.isPending} loading={saveCharter.isPending}>{t('organizationPage.saveCharter')}</Button>
              <Button tone="neutral" onClick={() => { if (canWriteTenant) start.mutate(); }} disabled={!canWriteTenant || start.isPending} loading={start.isPending}>{t('organizationPage.startOrVerifyCompany')}</Button>
            </Stack>
            <LocalizedMutationFeedback mutation={saveCharter} successMessage={t('organizationPage.charterSaved')} />
            <LocalizedMutationFeedback mutation={start} successMessage={t('organizationPage.companyStartedOrVerified')} />
          </Card>
          <Card title={t('organizationPage.createTenant')} headingLevel="h2">
            <Grid columns={2}>
              <FormField label={t('organizationPage.tenantSlug')}><TextInput value={tenantName} onChange={setTenantName} placeholder={t('organizationPage.secondCompany')} disabled={!canAccessOrganization || createTenant.isPending} /></FormField>
              <FormField label={t('organizationPage.companyName')}><TextInput value={companyName} onChange={setCompanyName} placeholder={t('organizationPage.secondCompany2')} disabled={!canAccessOrganization || createTenant.isPending} /></FormField>
            </Grid>
            <Stack direction="row" wrap spacing={1.5} alignItems="center">
              <Button onClick={() => { if (canAccessOrganization) createTenant.mutate(); }} disabled={!canAccessOrganization || !tenantName || !companyName || createTenant.isPending} loading={createTenant.isPending}>{t('organizationPage.createTenant')}</Button>
              <LocalizedMutationFeedback mutation={createTenant} successMessage={t('organizationPage.tenantCreated')} />
            </Stack>
            <LocalizedDataTable
              rows={tenants.data ?? []}
              getRowId={row => row.id}
              density="compact"
              minWidth={560}
              ariaLabel={t('organizationPage.createTenant')}
              columns={[
                { id: 'name', header: t('common.tenant'), render: row => <Text variant="bodyStrong">{row.name}</Text> },
                { id: 'company', header: t('common.company'), render: row => row.companyName },
                { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone="info" /> }
              ]}
            />
          </Card>
        </Grid>
        ) : null}
        {view === 'positions' ? (
        <>
        <SectionHeader
          title={t('organizationPage.positions')}
          description={t('organizationPage.positionLifecycle')}
          action={<StatusChip label={format.number(positions.data?.length ?? 0)} tone="neutral" />}
        />
        <Card padding="none">
          <LocalizedDataTable
            rows={positions.data ?? []}
            getRowId={row => row.id}
            density="compact"
            minWidth={960}
            ariaLabel={t('organizationPage.positions')}
            columns={[
              { id: 'name', header: t('common.position'), render: row => <Stack spacing={0.25}><Text variant="bodyStrong">{row.name}</Text><Text variant="caption">{t('organizationPage.versionLabel', { version: format.number(toFiniteNumber(row.version)) })}</Text></Stack> },
              { id: 'responsibilities', header: t('organizationPage.responsibilities'), render: row => row.responsibilities },
              { id: 'capabilities', header: t('organizationPage.capabilities'), render: row => row.capabilities.join(', ') },
              { id: 'budget', header: t('organizationPage.budgetMinorUnits'), render: row => <Text variant="mono">{format.moneyMinor(toFiniteNumber(row.budgetMinor), charter.data?.currency ?? 'CNY')}</Text> },
              { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={positionTone[row.status] ?? 'neutral'} /> },
              { id: 'actions', header: t('common.actions'), render: row => <Stack direction="row" spacing={1}>
                <Button size="small" tone="neutral" onClick={() => { if (canWriteTenant) setPositionStatus.mutate({ id: row.id, status: row.status === 'Frozen' ? 'Open' : 'Frozen' }); }} disabled={!canWriteTenant || setPositionStatus.isPending}>{row.status === 'Frozen' ? t('organizationPage.unfreeze') : t('organizationPage.freeze')}</Button>
                <Button size="small" tone="danger" onClick={() => { if (canWriteTenant) setPendingAction({ kind: 'closePosition', id: row.id, name: row.name }); }} disabled={!canWriteTenant || row.status === 'Closed' || setPositionStatus.isPending}>{t('organizationPage.close')}</Button>
              </Stack> }
            ]}
          />
          {pendingAction?.kind !== 'closePosition' ? setPositionStatusFeedback : null}
        </Card>
        <SectionHeader title={t('organizationPage.positionLifecycle')} />
        <Card>
          <Grid columns={2}>
            <Stack spacing={1.5}>
              <Text variant="h3">{t('organizationPage.mergePositions')}</Text>
              <Select searchable label={t('organizationPage.source')} value={mergeSource} onChange={setMergeSource} options={[{ value: '', label: t('organizationPage.selectSource') }, ...(positions.data ?? []).map(position => ({ value: position.id, label: position.name }))]} disabled={!canWriteTenant || mergePositions.isPending} />
              <Select searchable label={t('organizationPage.target')} value={mergeTarget} onChange={setMergeTarget} options={[{ value: '', label: t('organizationPage.selectTarget') }, ...(positions.data ?? []).map(position => ({ value: position.id, label: position.name }))]} disabled={!canWriteTenant || mergePositions.isPending} />
              <Stack direction="row" spacing={1.5} alignItems="center" wrap>
                <Button onClick={() => { if (canWriteTenant) setPendingAction({ kind: 'mergePositions' }); }} disabled={!canWriteTenant || !mergeSource || !mergeTarget || mergeSource === mergeTarget || mergePositions.isPending} loading={mergePositions.isPending}>{t('organizationPage.merge')}</Button>
                {pendingAction?.kind !== 'mergePositions' ? mergePositionsFeedback : null}
              </Stack>
            </Stack>
            <Stack spacing={1.5}>
              <Text variant="h3">{t('organizationPage.splitPosition')}</Text>
              <Select label={t('common.position')} value={splitId} onChange={setSplitId} options={[{ value: '', label: t('organizationPage.selectPosition') }, ...(positions.data ?? []).map(position => ({ value: position.id, label: position.name }))]} disabled={!canWriteTenant || splitPosition.isPending} />
              <Grid columns={2}>
                <FormField label={t('organizationPage.newName')}><TextInput value={splitName} onChange={setSplitName} disabled={!canWriteTenant || splitPosition.isPending} /></FormField>
                <FormField label={t('organizationPage.responsibilities')}><TextInput value={splitResponsibilities} onChange={setSplitResponsibilities} disabled={!canWriteTenant || splitPosition.isPending} /></FormField>
              </Grid>
              <Stack direction="row" spacing={1.5} alignItems="center" wrap>
                <Button tone="secondary" onClick={() => { if (canWriteTenant) splitPosition.mutate(); }} disabled={!canWriteTenant || !splitId || !splitName || splitPosition.isPending} loading={splitPosition.isPending}>{t('organizationPage.split')}</Button>
                <LocalizedMutationFeedback mutation={splitPosition} successMessage={t('organizationPage.positionSplit')} />
              </Stack>
            </Stack>
          </Grid>
        </Card>
        </>
        ) : null}
        {view === 'rehire' ? (
        <>
        <SectionHeader title={t('organizationPage.rehireWithBossApproval')} />
        <Card tone="warning">
          {!canRehire ? <LocalizedReadOnlyNotice description={t('organizationPage.rehireApprovalRequired')} /> : null}
          <Grid columns={3}>
            <Select searchable label={t('organizationPage.terminatedEmployeeID')} value={rehireEmployeeId} onChange={setRehireEmployeeId} options={[
              { value: '', label: t('evaluationsPage.selectEmployee') },
              ...(employees.data ?? []).filter(employee => employee.state === 'terminated').map(employee => ({ value: employee.id, label: `${employee.displayName} · ${employee.employeeNo}` }))
            ]} disabled={!canRehire || rehire.isPending} />
            <Select searchable label={t('organizationPage.openPositionID')} value={rehirePositionId} onChange={setRehirePositionId} options={[
              { value: '', label: t('organizationPage.selectPosition') },
              ...(positions.data ?? []).filter(position => position.status === 'Open').map(position => ({ value: position.id, label: position.name }))
            ]} disabled={!canRehire || rehire.isPending} />
            <FormField label={t('organizationPage.bossApprovalID')}><TextInput value={rehireApprovalId} onChange={setRehireApprovalId} disabled={!canRehire || rehire.isPending} /></FormField>
          </Grid>
          <Stack direction="row" wrap spacing={1.5} alignItems="center">
            <Button tone="secondary" disabled={!canRehire || !rehireEmployeeId || !rehirePositionId || !rehireApprovalId || rehire.isPending} loading={rehire.isPending} onClick={() => { if (canRehire) setPendingAction({ kind: 'rehire' }); }}>{t('organizationPage.rehireEmployee')}</Button>
            {pendingAction?.kind !== 'rehire' ? rehireFeedback : null}
          </Stack>
          <Text variant="caption">{t('organizationPage.privateMemoryRemainsIsolatedAfterRehireAndIsNotRestoredAutomatically')}</Text>
        </Card>
        </>
        ) : null}
        {view === 'positions' ? (
        <Grid columns={2}>
          <Card title={t('organizationPage.createPosition')} headingLevel="h3">
            <FormField label={t('common.name')}><TextInput value={positionName} onChange={setPositionName} placeholder={t('organizationPage.productLead')} disabled={!canWriteTenant || createPosition.isPending} /></FormField>
            <FormField label={t('organizationPage.responsibilities')}><TextInput value={responsibilities} onChange={setResponsibilities} placeholder={t('organizationPage.defineProductOpportunities')} disabled={!canWriteTenant || createPosition.isPending} /></FormField>
            <FormField label={t('organizationPage.capabilities')}><TextInput value={capabilities} onChange={setCapabilities} placeholder={t('organizationPage.productDefineResearchExecute')} disabled={!canWriteTenant || createPosition.isPending} /></FormField>
            <FormField label={t('organizationPage.budgetMinorUnits')}><TextInput value={budget} onChange={setBudget} inputProps={{ inputMode: 'numeric' }} disabled={!canWriteTenant || createPosition.isPending} /></FormField>
            <Stack direction="row" spacing={1.5} alignItems="center" wrap>
              <Button onClick={() => { if (canWriteTenant) createPosition.mutate(); }} disabled={!canWriteTenant || !positionName || createPosition.isPending} loading={createPosition.isPending}>{t('organizationPage.createPosition')}</Button>
              <LocalizedMutationFeedback mutation={createPosition} successMessage={t('organizationPage.positionCreated')} />
            </Stack>
          </Card>
          <Card title={t('organizationPage.recruitmentPipeline')} headingLevel="h3">
            <FormField label={t('organizationPage.candidateName')}><TextInput value={candidateName} onChange={setCandidateName} placeholder={t('organizationPage.candidateA')} disabled={!canWriteTenant || createCandidate.isPending} /></FormField>
            <FormField label={t('common.position')}>
              <Select label={t('common.position')} value={candidatePosition} onChange={setCandidatePosition} options={[
                { value: '', label: t('organizationPage.selectPosition') },
                ...(positions.data ?? []).map(position => ({ value: position.id, label: position.name }))
              ]} disabled={!canWriteTenant || createCandidate.isPending} />
            </FormField>
            <FormField label={t('organizationPage.modelVersion')}><TextInput value={candidateModel} onChange={setCandidateModel} disabled={!canWriteTenant || createCandidate.isPending} /></FormField>
            <FormField label={t('organizationPage.jobDescription')}><TextInput multiline minRows={3} value={candidateJobDescription} onChange={setCandidateJobDescription} placeholder={t('organizationPage.jobRelatedResponsibilitiesAndRequiredEvidence')} disabled={!canWriteTenant || createCandidate.isPending} /></FormField>
            <Stack direction="row" spacing={1.5} alignItems="center" wrap>
              <Button onClick={() => { if (canWriteTenant) createCandidate.mutate(); }} disabled={!canWriteTenant || !candidateName || !candidatePosition || !candidateJobDescription || createCandidate.isPending} loading={createCandidate.isPending}>{t('organizationPage.createCandidate')}</Button>
              <LocalizedMutationFeedback mutation={createCandidate} successMessage={t('organizationPage.candidateCreated')} />
            </Stack>
            <Text variant="caption">{localizedCount(t, format, 'organizationPage.employeesInTheCurrentTenant', employees.data?.length ?? 0)}</Text>
          </Card>
        </Grid>
        ) : null}
        <ConfirmDialog
          open={pendingAction !== null}
          title={pendingAction?.kind === 'closePosition' ? t('organizationPage.close') : pendingAction?.kind === 'mergePositions' ? t('organizationPage.merge') : t('organizationPage.rehireEmployee')}
          description={pendingAction?.kind === 'closePosition' ? pendingAction.name : pendingAction?.kind === 'mergePositions' ? `${positions.data?.find(position => position.id === mergeSource)?.name ?? mergeSource} → ${positions.data?.find(position => position.id === mergeTarget)?.name ?? mergeTarget}` : `${employees.data?.find(employee => employee.id === rehireEmployeeId)?.displayName ?? rehireEmployeeId}\n${positions.data?.find(position => position.id === rehirePositionId)?.name ?? rehirePositionId}\n${rehireApprovalId}`}
          confirmLabel={pendingAction?.kind === 'closePosition' ? t('organizationPage.close') : pendingAction?.kind === 'mergePositions' ? t('organizationPage.merge') : t('organizationPage.rehireEmployee')}
          cancelLabel={t('common.cancel')}
          tone="danger"
          loading={pendingAction?.kind === 'closePosition' ? setPositionStatus.isPending : pendingAction?.kind === 'mergePositions' ? mergePositions.isPending : rehire.isPending}
          requireText={pendingAction?.kind === 'closePosition' ? pendingAction.name : pendingAction?.kind === 'mergePositions' ? positions.data?.find(position => position.id === mergeSource)?.name : employees.data?.find(employee => employee.id === rehireEmployeeId)?.displayName}
          requireTextLabel={pendingAction?.kind === 'closePosition' ? t('common.typeToConfirm', { value: pendingAction.name }) : pendingAction?.kind === 'mergePositions' ? t('common.typeToConfirm', { value: positions.data?.find(position => position.id === mergeSource)?.name ?? mergeSource }) : t('common.typeToConfirm', { value: employees.data?.find(employee => employee.id === rehireEmployeeId)?.displayName ?? rehireEmployeeId })}
          onConfirm={() => {
            if (!pendingAction) return;
            if (pendingAction.kind === 'closePosition' && canWriteTenant) setPositionStatus.mutate({ id: pendingAction.id, status: 'Closed' });
            else if (pendingAction.kind === 'mergePositions' && canWriteTenant) mergePositions.mutate();
            else if (pendingAction.kind === 'rehire' && canRehire) rehire.mutate();
          }}
          onClose={() => { if (!setPositionStatus.isPending && !mergePositions.isPending && !rehire.isPending) setPendingAction(null); }}
        >
          {pendingActionFeedback}
        </ConfirmDialog>
      </Stack>
    </ContentContainer>
  );
}
