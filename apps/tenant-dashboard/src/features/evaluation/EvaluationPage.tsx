import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Box } from '@mui/material';
import {
  Button, Card, ContentContainer, FormField, Grid, MetricCard,
  PageHeader, Select, Stack, StatusChip, Text, TextInput
} from '@regent/ui-shared';
import { LocalizedDataTable } from '../common/LocalizedDataTable';
import { LocalizedPermissionDenied } from '../common/LocalizedPermissionDenied';
import { useTranslation } from 'react-i18next';
import { useTenantFormatting } from '../../hooks/useTenantFormatting';
import { useAuth } from '../../app/useAuth';
import { canReadEmployees as hasEmployeeReadAccess, getTenantAccess } from '../../app/accessPolicy';
import { LocalizedErrorState } from '../common/LocalizedErrorState';
import { LocalizedLoadingState } from '../common/LocalizedLoadingState';
import { LocalizedMutationFeedback } from '../common/LocalizedMutationFeedback';
import { api } from '../../lib/api-client/api';
import { localizedIntegerRangeError, localizedPositiveIntegerError } from '../../lib/localizedValidation';
import { useDomainLabels } from '../../lib/domainLabels';
import { stableOccurrenceKeys } from '../../lib/stableKeys';
import { toFiniteNumber } from '../../lib/formatting';
import { localizedCount } from '../../lib/localizedCount';

export function EvaluationPage() {
  const format = useTenantFormatting();
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const queryClient = useQueryClient();
  const { session } = useAuth();
  const canReadEmployees = hasEmployeeReadAccess(getTenantAccess(session));
  const suites = useQuery({ queryKey: ['evaluation-suites'], queryFn: api.evaluationSuites });
  const runs = useQuery({ queryKey: ['evaluations'], queryFn: api.evaluations });
  const qa = useQuery({ queryKey: ['evaluation-qa'], queryFn: api.evaluationQa });
  const employees = useQuery({ queryKey: ['employees'], queryFn: api.employees, enabled: canReadEmployees });
  const [candidateEmployeeId, setCandidateEmployeeId] = useState('');
  const [suiteId, setSuiteId] = useState('');
  const [repeats, setRepeats] = useState('');
  const [sampleCount, setSampleCount] = useState('');
  const [successes, setSuccesses] = useState('');
  const [baselineSuccesses, setBaselineSuccesses] = useState('');
  const [discordantA, setDiscordantA] = useState('');
  const [discordantB, setDiscordantB] = useState('');
  const [calibrationPassed, setCalibrationPassed] = useState('');
  const run = useMutation({
    mutationFn: ({ suiteId: selectedSuiteId, candidateEmployeeId: employeeId }: { suiteId: string; candidateEmployeeId: string }) => api.runEvaluation(selectedSuiteId, employeeId),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['evaluations'] })
  });
  const gate = useMutation({
    mutationFn: () => api.runQaGate({
      suiteId, candidateEmployeeId, repeats: Number(repeats), sampleCount: Number(sampleCount),
      successes: Number(successes), baselineSuccesses: Number(baselineSuccesses),
      discordantA: Number(discordantA), discordantB: Number(discordantB), calibrationPassed: calibrationPassed === 'true'
    }), onSuccess: () => queryClient.invalidateQueries({ queryKey: ['evaluation-qa'] })
  });

  if (suites.isLoading || runs.isLoading || qa.isLoading) return <LocalizedLoadingState />;
  const queryError = suites.error ?? runs.error ?? qa.error;
  if (queryError) return <LocalizedErrorState error={queryError} />;

  const employeeLookupBlocked = !canReadEmployees || employees.isLoading || Boolean(employees.error);
  const validCandidate = !employeeLookupBlocked && employees.data?.some(employee => employee.id === candidateEmployeeId) === true;
  const validSuite = suites.data?.some(suite => suite.id === suiteId) === true;
  const sampleSize = Number(sampleCount);
  const calibrations = qa.data?.calibrations ?? [];
  const calibrationKeys = stableOccurrenceKeys(calibrations.map(row =>
    `${row.sampleCount ?? ''}:${row.agreement ?? ''}:${row.kappa ?? ''}`
  ));
  const gateError = employeeLookupBlocked ? null
    : !validCandidate ? t('evaluationsPage.selectLoadedEmployee')
    : !validSuite ? t('evaluationsPage.selectLoadedSuite')
      : localizedPositiveIntegerError(repeats, t('evaluationsPage.repeats'), t)
        ?? localizedPositiveIntegerError(sampleCount, t('evaluationsPage.sampleCount'), t)
        ?? localizedIntegerRangeError(successes, t('evaluationsPage.successes'), 0, Number.isSafeInteger(sampleSize) ? sampleSize : Number.MAX_SAFE_INTEGER, t)
        ?? localizedIntegerRangeError(baselineSuccesses, t('evaluationsPage.baselineSuccesses'), 0, Number.isSafeInteger(sampleSize) ? sampleSize : Number.MAX_SAFE_INTEGER, t)
        ?? localizedIntegerRangeError(discordantA, t('evaluationsPage.discordantA'), 0, Number.MAX_SAFE_INTEGER, t)
        ?? localizedIntegerRangeError(discordantB, t('evaluationsPage.discordantB'), 0, Number.MAX_SAFE_INTEGER, t)
        ?? (calibrationPassed === '' ? t('evaluationsPage.calibrationPassed') : null);
  const candidateOptions = [
    { value: '', label: t('evaluationsPage.selectEmployee') },
    ...(canReadEmployees ? employees.data ?? [] : []).map(employee => ({ value: employee.id, label: `${employee.displayName} · ${employee.employeeNo}` }))
  ];
  const suiteOptions = [
    { value: '', label: t('evaluationsPage.selectSuite') },
    ...(suites.data ?? []).map(suite => ({ value: suite.id, label: t('evaluationsPage.suiteVersion', { name: suite.name, version: format.number(toFiniteNumber(suite.version)) }) }))
  ];

  return (
    <ContentContainer>
      <Stack spacing={3}>
        <PageHeader title={t('evaluationsPage.modelEvaluation')} description={t('evaluationsPage.versionedSuitesIndependentJudgesCalibrationAndStatisticalReleaseGates')} />
        <Grid columns={4}>
          <MetricCard label={t('evaluationsPage.benchmarkSuites')} value={suites.data?.length ?? 0} icon="evaluation" />
          <MetricCard label={t('evaluationsPage.evaluationRuns')} value={runs.data?.length ?? 0} icon="activity" />
          <MetricCard label={t('evaluationsPage.judgeCalibration')} value={calibrations.length} icon="evaluation" />
          <MetricCard label={t('evaluationsPage.qAGates')} value={qa.data?.gates?.length ?? 0} icon="governance" tone={(qa.data?.gates?.length ?? 0) > 0 ? 'info' : 'default'} />
        </Grid>
        {!canReadEmployees ? <LocalizedPermissionDenied compact description={t('access.employeesReadRequired')} /> : null}
        {canReadEmployees && employees.error ? <LocalizedErrorState error={employees.error} onRetry={() => void employees.refetch()} /> : null}
        <Card padding="small" title={t('evaluationsPage.runEvaluation')}>
          <Grid columns={2}>
            <Select label={t('evaluationsPage.candidateEmployee')} value={candidateEmployeeId} onChange={setCandidateEmployeeId} disabled={employeeLookupBlocked} options={candidateOptions} />
            <Select label={t('evaluationsPage.evaluationSuite')} value={suiteId} onChange={setSuiteId} disabled={employeeLookupBlocked} options={suiteOptions} />
          </Grid>
          <Button onClick={() => run.mutate({ suiteId, candidateEmployeeId })} disabled={employeeLookupBlocked || !validCandidate || !validSuite || run.isPending} loading={run.isPending}>
            {t('evaluationsPage.runEvaluation')}
          </Button>
          <LocalizedMutationFeedback mutation={run} successMessage={t('evaluationsPage.evaluationRunCompleted')} />
        </Card>
        <Grid columns={2}>
          <Card padding="small" title={t('evaluationsPage.benchmarkSuites')}>
            <LocalizedDataTable
              density="compact"
              rows={suites.data ?? []}
              getRowId={suite => suite.id}
              emptyTitle={t('evaluationsPage.noEvaluationSuites')}
              emptyDescription={t('evaluationsPage.createAVersionedSuiteBeforeRunningAnEvaluation')}
              columns={[
                { id: 'suite', header: t('evaluationsPage.suite'), render: suite => <Text variant="bodyStrong" component="h3">{t('evaluationsPage.v', { value0: suite.name, value1: format.number(toFiniteNumber(suite.version)) })}</Text> },
                { id: 'cases', header: t('evaluationsPage.cases'), render: suite => localizedCount(t, format, 'evaluationsPage.cases', toFiniteNumber(suite.caseCount) ?? 0) },
                { id: 'actions', header: t('common.actions'), align: 'right', render: suite => <Button size="small" tone="neutral" disabled={suite.id === suiteId} onClick={() => setSuiteId(suite.id)}>{t('common.select')}</Button> }
              ]}
            />
          </Card>
          <Card padding="small" title={t('evaluationsPage.qAGate')}>
            <Box component="fieldset" disabled={employeeLookupBlocked} sx={{ border: 0, m: 0, p: 0, minWidth: 0 }}>
              <Grid columns={2}>
                <FormField label={t('evaluationsPage.repeats')}><TextInput value={repeats} onChange={setRepeats} inputProps={{ inputMode: 'numeric' }} /></FormField>
                <FormField label={t('evaluationsPage.sampleCount')}><TextInput value={sampleCount} onChange={setSampleCount} inputProps={{ inputMode: 'numeric' }} /></FormField>
                <FormField label={t('evaluationsPage.successes')}><TextInput value={successes} onChange={setSuccesses} inputProps={{ inputMode: 'numeric' }} /></FormField>
                <FormField label={t('evaluationsPage.baselineSuccesses')}><TextInput value={baselineSuccesses} onChange={setBaselineSuccesses} inputProps={{ inputMode: 'numeric' }} /></FormField>
                <FormField label={t('evaluationsPage.discordantA')}><TextInput value={discordantA} onChange={setDiscordantA} inputProps={{ inputMode: 'numeric' }} /></FormField>
                <FormField label={t('evaluationsPage.discordantB')}><TextInput value={discordantB} onChange={setDiscordantB} inputProps={{ inputMode: 'numeric' }} /></FormField>
              </Grid>
              <Select label={t('evaluationsPage.calibrationPassed')} value={calibrationPassed} onChange={setCalibrationPassed} disabled={employeeLookupBlocked} options={[
                { value: '', label: t('common.select') },
                { value: 'true', label: t('common.yes') },
                { value: 'false', label: t('common.no') }
              ]} />
              <Button onClick={() => gate.mutate()} disabled={employeeLookupBlocked || !!gateError || gate.isPending} loading={gate.isPending}>{t('evaluationsPage.evaluateQAGate')}</Button>
              {gateError ? <Text color="error">{gateError}</Text> : null}
            </Box>
            <LocalizedMutationFeedback mutation={gate} successMessage={t('evaluationsPage.qAGateEvaluated')} />
          </Card>
        </Grid>
        <Card padding="small" title={t('evaluationsPage.evaluationRuns')}>
          <LocalizedDataTable density="compact" rows={runs.data ?? []} getRowId={row => row.id} columns={[
            { id: 'suite', header: t('evaluationsPage.suite'), render: row => row.suiteId },
            { id: 'candidate', header: t('common.candidate'), render: row => row.candidateEmployeeId },
            { id: 'score', header: t('evaluationsPage.score'), render: row => format.number(toFiniteNumber(row.score)) },
            { id: 'safety', header: t('evaluationsPage.safety'), render: row => <StatusChip label={row.safetyPassed ? domainLabel('Pass') : domainLabel('Fail')} tone={row.safetyPassed ? 'success' : 'error'} /> },
            { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={row.status === 'Approved' ? 'success' : 'error'} /> }
          ]} />
        </Card>
        <Grid columns={2}>
          <Card padding="small" title={t('evaluationsPage.judgeCalibration')}>
            <LocalizedDataTable density="compact" rows={calibrations} getRowId={(_row, index) => calibrationKeys[index]} columns={[
              { id: 'samples', header: t('evaluationsPage.samples'), render: row => format.number(toFiniteNumber(row.sampleCount)) },
              { id: 'agreement', header: t('evaluationsPage.agreement'), render: row => format.percent(toFiniteNumber(row.agreement)) },
              { id: 'kappa', header: t('evaluationsPage.kappa'), render: row => format.number(toFiniteNumber(row.kappa), { minimumFractionDigits: 2, maximumFractionDigits: 2 }) },
              { id: 'status', header: t('common.status'), render: row => <StatusChip label={row.passed ? domainLabel('Pass') : domainLabel('Fail')} tone={row.passed ? 'success' : 'error'} /> }
            ]} />
          </Card>
          <Card padding="small" title={t('evaluationsPage.qAGates')}>
            <LocalizedDataTable density="compact" rows={qa.data?.gates ?? []} getRowId={row => row.id ?? ''} columns={[
              { id: 'suite', header: t('evaluationsPage.suite'), render: row => row.suiteId ?? '' },
              { id: 'interval', header: t('evaluationsPage.wilson95'), render: row => row.scoreInterval ? t('common.interval', { low: format.percent(toFiniteNumber(row.scoreInterval.low)), high: format.percent(toFiniteNumber(row.scoreInterval.high)) }) : t('common.notAvailable') },
              { id: 'contamination', header: t('evaluationsPage.contaminated'), render: row => format.number(toFiniteNumber(row.contaminatedCases)) },
              { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone={row.status === 'Approved' ? 'success' : 'error'} /> }
            ]} />
          </Card>
        </Grid>
      </Stack>
    </ContentContainer>
  );
}
