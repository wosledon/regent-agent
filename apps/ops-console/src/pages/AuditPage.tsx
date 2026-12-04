import { useEffect, useMemo } from 'react';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router-dom';
import { Button, Card, FreshnessBadge, PageHeader, Stack, StatusChip, Text } from '@regent/ui-shared';
import { AuditDetailDialog } from '../components/audit/AuditDetailDialog';
import { AuditFilters } from '../components/audit/AuditFilters';
import { AuditList } from '../components/audit/AuditList';
import { LocalizedErrorState, LocalizedLoadingState } from '../components/LocalizedStates';
import { api, getApiErrorRequestId } from '../lib/api';
import {
  normalizeAuditSearchParams,
  readAuditUrlState,
  toAuditRequestQuery
} from '../lib/auditQuery';
import { auditCsvFilename, buildAuditCsv } from '../lib/auditCsv';
import { localizedOpsErrorMessage, isInvalidCursorError } from '../lib/errorMessages';
import { useOpsFormatter } from '../lib/formatting';
import { opsQueryKeys } from '../lib/queryKeys';
import { useIsMobile } from '../lib/useIsMobile';
import { clearCursorPage, useUrlCursorPage } from '../lib/useUrlCursorPage';

const auditPollingInterval = 30_000;

export function AuditPage({ operatorId }: { operatorId: string }) {
  const { t } = useTranslation();
  const format = useOpsFormatter();
  const isMobile = useIsMobile();
  const [params, setParams] = useSearchParams();
  const pagination = useUrlCursorPage();
  const urlState = useMemo(() => readAuditUrlState(params), [params]);
  const query = useMemo(() => toAuditRequestQuery(urlState.query), [urlState]);
  const filtersValid = urlState.validation.valid;
  const eventId = urlState.eventId;

  useEffect(() => {
    const normalized = normalizeAuditSearchParams(params);
    if (normalized.toString() !== params.toString()) setParams(normalized, { replace: true });
  }, [params, setParams]);

  const audit = useQuery({
    queryKey: opsQueryKeys.audit(operatorId, query),
    queryFn: ({ signal }) => api.audit(query, { signal }),
    enabled: filtersValid,
    staleTime: auditPollingInterval,
    refetchInterval: filtersValid ? auditPollingInterval : false,
    refetchIntervalInBackground: false,
    placeholderData: keepPreviousData
  });
  const auditDetail = useQuery({
    queryKey: opsQueryKeys.auditDetail(operatorId, eventId ?? ''),
    queryFn: ({ signal }) => api.auditDetail(eventId ?? '', { signal }),
    enabled: filtersValid && Boolean(eventId)
  });

  const rows = audit.data?.items ?? [];
  const auditError = filtersValid ? audit.error : null;
  const initialLoading = filtersValid && audit.isLoading && !audit.data && !audit.error;
  const initialError = filtersValid && Boolean(audit.error) && !audit.data;
  const listUpdating = filtersValid && (audit.isPlaceholderData || audit.isFetching);
  const hasFilters = Boolean(query.operator || query.action || query.target || query.requestId || query.tenantId || query.from || query.to);
  const invalidCursor = isInvalidCursorError(auditError);
  const listRequestId = auditError ? getApiErrorRequestId(auditError) : null;
  const stale = filtersValid && (Boolean(audit.error && audit.data) || Boolean(audit.data && audit.isStale) || audit.isPlaceholderData);
  const actionStyle = { width: { xs: '100%', sm: 'auto' }, minHeight: { xs: 44 } };

  const updateListParams = (changes: Record<string, string | null>) => {
    const next = new URLSearchParams(params);
    for (const [key, value] of Object.entries(changes)) {
      if (value) next.set(key, value);
      else next.delete(key);
    }
    // Validated fields can repair the URL while unrelated filters remain invalid.
    // Query enablement still requires the complete URL state to validate.
    clearCursorPage(next);
    next.delete('event');
    setParams(next, { replace: true });
  };

  const openDetail = (auditId: string) => {
    if (listUpdating) return;
    const next = new URLSearchParams(params);
    next.set('event', auditId);
    setParams(next, { replace: true });
  };

  const closeDetail = () => {
    const next = new URLSearchParams(params);
    next.delete('event');
    setParams(next, { replace: true });
  };

  const resetPagination = () => {
    const next = new URLSearchParams(params);
    clearCursorPage(next);
    setParams(next, { replace: true });
  };

  const exportCurrentPage = () => {
    if (!filtersValid || !audit.data || listUpdating) return;
    const blob = new Blob([buildAuditCsv(audit.data.items)], { type: 'text/csv;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const anchor = document.createElement('a');
    anchor.href = url;
    anchor.download = auditCsvFilename(audit.data.snapshot_at);
    anchor.style.display = 'none';
    document.body.appendChild(anchor);
    anchor.click();
    anchor.remove();
    URL.revokeObjectURL(url);
  };

  return <Stack spacing={2.5}>
    <PageHeader
      title={t('auditPage.title')}
      description={t('auditPage.description')}
      actions={<>
        <Button tone="neutral" onClick={() => void audit.refetch()} loading={filtersValid && audit.isFetching} disabled={!filtersValid} sx={actionStyle}>{t('auditPage.refresh')}</Button>
        <Button tone="secondary" onClick={exportCurrentPage} disabled={!filtersValid || !audit.data || listUpdating} sx={actionStyle}>
          {t('auditPage.exportCurrentPage')}
        </Button>
      </>}
    />
    <Text variant="caption">{t('auditPage.exportNotice')}</Text>
    {filtersValid && audit.isPlaceholderData ? <div role="status" aria-live="polite"><StatusChip label={t('auditPage.updating')} tone="warning" /></div> : null}

    <AuditFilters query={query} drafts={urlState.drafts} onChange={updateListParams} action={filtersValid && audit.data && !initialError ? <Text variant="caption">{t('auditPage.resultSummary', {
      matched: format.number(audit.data.matched_total),
      shown: format.number(rows.length)
    })}</Text> : undefined} />

    {auditError ? <LocalizedErrorState
      inline
      stale={stale}
      message={invalidCursor ? t('auditPage.invalidCursor') : localizedOpsErrorMessage(auditError, t)}
      requestId={listRequestId}
      onRetry={invalidCursor ? resetPagination : () => void audit.refetch()}
    /> : null}
    {invalidCursor ? <Button tone="neutral" onClick={resetPagination} sx={actionStyle}>{t('auditPage.resetToFirstPage')}</Button> : null}

    {!filtersValid || initialError ? null : <Card title={t('auditPage.cardTitle')} padding="small" footer={audit.data ? <Stack spacing={1} sx={{ minWidth: 0 }}>
      <Stack direction="row" spacing={1} wrap alignItems="center">
        <FreshnessBadge freshness={stale ? 'stale' : 'fresh'} label={stale ? t('common.domain.stale') : t('auditPage.fresh')} />
        <Text variant="caption">{t('auditPage.snapshotAt', { time: format.dateTime(audit.data.snapshot_at) })}</Text>
        <Text variant="caption">{t('auditPage.browserUpdatedAt', { time: format.dateTime(audit.dataUpdatedAt) })}</Text>
      </Stack>
      <Stack direction="row" spacing={1} wrap alignItems="center">
        <Text variant="caption">{t('auditPage.snapshotNotice')}</Text>
        {audit.data.truncated ? <StatusChip label={t('auditPage.truncated')} tone="warning" /> : null}
      </Stack>
    </Stack> : undefined}>
      {initialLoading ? <LocalizedLoadingState /> : null}
      {audit.data ? <AuditList
        rows={rows}
        isMobile={isMobile}
        updating={listUpdating}
        hasFilters={hasFilters}
        onOpen={openDetail}
      /> : null}
    </Card>}

    {filtersValid && audit.data ? <Stack direction={isMobile ? 'column' : 'row'} spacing={1} alignItems={isMobile ? 'stretch' : 'center'} sx={{ justifyContent: 'space-between' }}>
      <Button tone="neutral" disabled={!pagination.hasPrevious || listUpdating} onClick={pagination.previousPage} sx={isMobile ? actionStyle : undefined}>
        {t('auditPage.previous')}
      </Button>
      <Text variant="caption">{t('auditPage.page', { page: pagination.page })}</Text>
      <Button tone="neutral" disabled={!audit.data.next_cursor || listUpdating} onClick={() => pagination.nextPage(audit.data.next_cursor)} sx={isMobile ? actionStyle : undefined}>
        {t('auditPage.next')}
      </Button>
    </Stack> : null}

    {filtersValid && eventId ? <AuditDetailDialog
      auditId={eventId}
      detail={auditDetail.data}
      loading={auditDetail.isLoading}
      error={auditDetail.error}
      onClose={closeDetail}
      onRetry={() => void auditDetail.refetch()}
    /> : null}
  </Stack>;
}
