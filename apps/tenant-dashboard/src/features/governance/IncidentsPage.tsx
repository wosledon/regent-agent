import { useQuery } from '@tanstack/react-query';
import { Card, ContentContainer, EmptyState, PageHeader, Stack, StatusChip } from '@regent/ui-shared';
import { useTranslation } from 'react-i18next';
import { LocalizedDataTable } from '../common/LocalizedDataTable';
import { LocalizedErrorState } from '../common/LocalizedErrorState';
import { LocalizedLoadingState } from '../common/LocalizedLoadingState';
import { SecurityWorkspaceTabs } from './SecurityWorkspaceTabs';
import { api } from '../../lib/api-client/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { governanceRiskTone, governanceStatusTone } from './governancePresentation';

export function IncidentsPage() {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const incidents = useQuery({ queryKey: ['governance'], queryFn: api.governance });
  if (incidents.isLoading) return <LocalizedLoadingState />;
  if (incidents.error) return <LocalizedErrorState error={incidents.error} onRetry={() => void incidents.refetch()} />;
  const rows = incidents.data?.incidents ?? [];
  return (
    <ContentContainer>
      <Stack spacing={3}>
        <PageHeader title={t('governancePage.securityIncidents')} description={t('governancePage.localIncidentRecordsWillAppearHere')} />
        <SecurityWorkspaceTabs value="incidents" />
        <Card padding="small">
          {rows.length === 0 ? (
            <EmptyState title={t('governancePage.noOpenIncidents')} description={t('governancePage.localIncidentRecordsWillAppearHere')} compact />
          ) : (
            <LocalizedDataTable
              rows={rows}
              getRowId={row => row.id ?? ''}
              density="compact"
              minWidth={760}
              ariaLabel={t('governancePage.securityIncidents')}
              columns={[
                { id: 'title', header: t('governancePage.incident'), render: row => row.title ?? '' },
                { id: 'severity', header: t('common.severity'), render: row => <StatusChip label={domainLabel(row.severity ?? '')} tone={governanceRiskTone(row.severity ?? '')} /> },
                { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status ?? '')} tone={governanceStatusTone(row.status ?? '')} /> },
                { id: 'commander', header: t('governancePage.incidentCommander'), render: row => row.commander ?? t('common.notAvailable') }
              ]}
            />
          )}
        </Card>
      </Stack>
    </ContentContainer>
  );
}
