import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Button,
  Card,
  ContentContainer,
  EmptyState,
  FilterBar,
  FormField,
  Icon,
  PageHeader,
  ProjectRoadmap,
  SegmentedControl,
  Select,
  SemanticLink,
  Stack,
  StatusChip,
  Text,
  TextInput,
  type ChipTone
} from '@regent/ui-shared';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router-dom';
import { useTenantFormatting } from '../../hooks/useTenantFormatting';
import { LocalizedErrorState } from '../common/LocalizedErrorState';
import { LocalizedLoadingState } from '../common/LocalizedLoadingState';
import { LocalizedFreshnessBadge } from '../common/LocalizedFreshnessBadge';
import { LocalizedMutationFeedback } from '../common/LocalizedMutationFeedback';
import { LocalizedDataTable } from '../common/LocalizedDataTable';
import { api } from '../../lib/api-client/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { toFiniteNumber } from '../../lib/formatting';
import { localizedCurrencyError, localizedIntegerRangeError, localizedPositiveIntegerError, localizedRequiredTextError } from '../../lib/localizedValidation';

const healthTone: Record<string, ChipTone> = {
  on_track: 'success',
  at_risk: 'warning',
  blocked: 'error',
  pending_acceptance: 'info',
  live: 'success',
  failed: 'error'
};

export function ProjectListPage() {
  const format = useTenantFormatting();
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const queryClient = useQueryClient();
  const { data, isLoading, error } = useQuery({ queryKey: ['projects'], queryFn: api.projects });
  const [createOpen, setCreateOpen] = useState(false);
  const [name, setName] = useState('');
  const [owner, setOwner] = useState('Controller');
  const [mission, setMission] = useState('');
  const [targetDays, setTargetDays] = useState('14');
  const [budgetMinor, setBudgetMinor] = useState('500000');
  const [currency, setCurrency] = useState('CNY');
  const [search, setSearch] = useState('');
  const [healthFilter, setHealthFilter] = useState('all');
  const [searchParams, setSearchParams] = useSearchParams();
  const view = searchParams.get('view') === 'roadmap' ? 'roadmap' : 'table';
  const setView = (next: string) => setSearchParams(current => {
    const updated = new URLSearchParams(current);
    if (next === 'roadmap') updated.set('view', 'roadmap'); else updated.delete('view');
    return updated;
  }, { replace: true });
  const projects = data ?? [];
  const filteredProjects = projects.filter(project => {
    const matchesHealth = healthFilter === 'all' || project.health === healthFilter;
    const text = `${project.name} ${project.owner} ${project.stage} ${project.health}`.toLowerCase();
    return matchesHealth && (!search.trim() || text.includes(search.trim().toLowerCase()));
  });
  const createError = localizedRequiredTextError(name, t('common.name'), t)
    ?? localizedRequiredTextError(owner, t('projectsPage.owner'), t)
    ?? localizedRequiredTextError(mission, t('projectsPage.mission'), t)
    ?? localizedPositiveIntegerError(targetDays, t('projectsPage.targetDays'), t)
    ?? localizedIntegerRangeError(budgetMinor, t('projectsPage.budgetMinorUnits'), 0, Number.MAX_SAFE_INTEGER, t)
    ?? localizedCurrencyError(currency, t);
  const create = useMutation({
    mutationFn: () => {
      if (createError) throw new Error(createError);
      return api.createProject({ name: name.trim(), owner: owner.trim(), mission: mission.trim(), targetDays: Number(targetDays), budgetMinor: Number(budgetMinor), currency: currency.trim().toUpperCase() });
    },
    onSuccess: async () => {
      setName('');
      setMission('');
      setCreateOpen(false);
      await queryClient.invalidateQueries({ queryKey: ['projects'] });
    }
  });

  if (isLoading) return <LocalizedLoadingState />;
  if (error) return <LocalizedErrorState error={error} />;

  return (
    <ContentContainer>
      <Stack spacing={3}>
        <PageHeader
          title={t('projectsPage.projects')}
          description={t('projectsPage.deterministicHealthDeliveryFreshnessAndEvidenceGatedProgress')}
          actions={
            <Button tone={createOpen ? 'neutral' : 'primary'} onClick={() => setCreateOpen((open) => !open)} disabled={create.isPending}>
              {createOpen ? t('common.cancel') : t('projectsPage.createProject')}
            </Button>
          }
        />
        {createOpen ? (
          <Card title={t('projectsPage.createProject')} headingLevel="h2">
            <Stack spacing={2}>
              <Stack direction="row" spacing={2} wrap>
                <Stack sx={{ flex: '1 1 240px' }}>
                  <FormField label={t('common.name')} required>
                    <TextInput value={name} onChange={setName} />
                  </FormField>
                </Stack>
                <Stack sx={{ flex: '1 1 240px' }}>
                  <FormField label={t('projectsPage.owner')} required>
                    <TextInput value={owner} onChange={setOwner} />
                  </FormField>
                </Stack>
              </Stack>
              <FormField label={t('projectsPage.mission')} required>
                <TextInput value={mission} onChange={setMission} multiline minRows={2} />
              </FormField>
              <Stack direction="row" spacing={2} wrap>
                <Stack sx={{ flex: '1 1 180px' }}>
                  <FormField label={t('projectsPage.targetDays')} required>
                    <TextInput value={targetDays} onChange={setTargetDays} />
                  </FormField>
                </Stack>
                <Stack sx={{ flex: '1 1 180px' }}>
                  <FormField label={t('projectsPage.budgetMinorUnits')} required>
                    <TextInput value={budgetMinor} onChange={setBudgetMinor} />
                  </FormField>
                </Stack>
                <Stack sx={{ flex: '1 1 140px' }}>
                  <FormField label={t('common.currency')} required>
                    <TextInput value={currency} onChange={setCurrency} />
                  </FormField>
                </Stack>
              </Stack>
              <Stack direction="row" spacing={2} wrap alignItems="center">
                <Button
                  onClick={() => create.mutate()}
                  disabled={!!createError || create.isPending}
                  loading={create.isPending}
                >
                  {t('projectsPage.createProject')}
                </Button>
                <Button tone="neutral" onClick={() => setCreateOpen(false)} disabled={create.isPending}>{t('common.cancel')}</Button>
                <LocalizedMutationFeedback mutation={create} successMessage={t('projectsPage.projectCreated')} />
              </Stack>
              {createError ? <Text color="error">{createError}</Text> : null}
            </Stack>
          </Card>
        ) : null}
        {projects.length > 0 ? <FilterBar>
          <Stack sx={{ flex: '1 1 260px' }}>
            <TextInput value={search} onChange={setSearch} placeholder={t('projectsPage.projects')} startAdornment={<Icon name="search" />} inputProps={{ 'aria-label': t('projectsPage.projects') }} />
          </Stack>
          <Stack sx={{ width: { xs: '100%', sm: 220 } }}>
            <Select label={t('common.status')} value={healthFilter} onChange={setHealthFilter} options={[
              { value: 'all', label: t('common.all') },
              ...Array.from(new Set(projects.map(project => project.health))).map(value => ({ value, label: domainLabel(value) }))
            ]} />
          </Stack>
        </FilterBar> : null}
        {projects.length ? <Stack direction="row" sx={{ justifyContent: 'flex-end' }}><SegmentedControl ariaLabel={t('projectsPage.view')} value={view} onChange={setView} options={[{ value: 'table', label: t('projectsPage.tableView') }, { value: 'roadmap', label: t('projectsPage.roadmapView') }]} /></Stack> : null}
        {!projects.length ? (
          <EmptyState
            title={t('projectsPage.noProjects')}
            description={t('projectsPage.createAProjectFromTheCompanyCharterToBeginDelivery')}
          />
        ) : !filteredProjects.length ? (
          <EmptyState title={t('common.noRecords')} description={t('common.notAvailable')} compact />
        ) : view === 'roadmap' ? (
          <Card padding="normal">
            <ProjectRoadmap
              projects={filteredProjects}
              ariaLabel={t('projectsPage.projectRoadmap')}
              formatDate={value => format.date(value)}
              formatMoney={(value, currency) => format.moneyMinor(value === null ? null : Number(value), currency)}
              formatPercent={value => format.percent(value)}
              healthLabel={domainLabel}
              stageLabel={domainLabel}
              budgetLabel={t('common.domain.budget')}
              stageHeaderLabel={t('common.stage')}
            />
          </Card>
        ) : (
          <Card padding="none">
            <LocalizedDataTable
              rows={filteredProjects}
              getRowId={(project) => project.id}
              density="compact"
              stickyHeader
              minWidth={960}
              ariaLabel={t('projectsPage.projects')}
              columns={[
                {
                  id: 'name',
                  header: t('common.name'),
                  render: (project) => (
                    <SemanticLink href={`/projects/${project.id}`}>
                      <Text variant="bodyStrong">{project.name}</Text>
                    </SemanticLink>
                  )
                },
                {
                  id: 'health',
                  header: t('common.status'),
                  render: (project) => <StatusChip tone={healthTone[project.health] ?? 'neutral'} label={domainLabel(project.health)} />
                },
                { id: 'owner', header: t('projectsPage.owner'), render: (project) => project.owner },
                { id: 'target', header: t('projectsPage.target'), render: (project) => format.date(project.targetAt) },
                {
                  id: 'budget',
                  header: t('common.amount'),
                  render: (project) => (
                    <Text variant="mono">
                      {t('common.budgetUsage', {
                        spent: format.moneyMinor(toFiniteNumber(project.spentMinor), project.currency),
                        budget: format.moneyMinor(toFiniteNumber(project.budgetMinor), project.currency)
                      })}
                    </Text>
                  )
                },
                {
                  id: 'freshness',
                  header: t('common.freshnessLabel'),
                  render: (project) => <LocalizedFreshnessBadge freshness={project.freshness} />
                }
              ]}
            />
          </Card>
        )}
      </Stack>
    </ContentContainer>
  );
}
