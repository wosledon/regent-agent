import { useState } from 'react';
import { useMutation, useQuery } from '@tanstack/react-query';
import { Button, Card, ConfirmDialog, EmptyState, FormField, FreshnessBadge, SectionHeader, Stack, StatusChip, Text, TextInput } from '@regent/ui-shared';
import { useTranslation } from 'react-i18next';
import { LocalizedErrorState } from '../common/LocalizedErrorState';
import { LocalizedLoadingState } from '../common/LocalizedLoadingState';
import { LocalizedMutationFeedback } from '../common/LocalizedMutationFeedback';
import { api } from '../../lib/api-client/api';
import { useDomainLabels } from '../../lib/domainLabels';
import { useTenantFormatting } from '../../hooks/useTenantFormatting';
import { toFiniteNumber } from '../../lib/formatting';
import { useAuth } from '../../app/useAuth';
import { localizedRequiredTextError, localizedSpecificTextError, localizedGenericReasonDefaults } from '../../lib/localizedValidation';
import { canManageMemory, getTenantAccess } from '../../app/accessPolicy';

interface MemoryReviewQueueProps {
  onChanged: () => void | Promise<void>;
}

type Claim = Awaited<ReturnType<typeof api.memoryReviewQueue>>[number];

export function MemoryReviewQueue({ onChanged }: MemoryReviewQueueProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useTenantFormatting();
  const { session } = useAuth();
  const canManage = canManageMemory(getTenantAccess(session));
  const [pending, setPending] = useState<{ claim: Claim; decision: 'Approve' | 'Reject' } | null>(null);
  const [reviewer, setReviewer] = useState(session?.displayName ?? session?.email ?? '');
  const [note, setNote] = useState('');
  const [publishedClaimIds, setPublishedClaimIds] = useState<Set<string>>(() => new Set());
  const [refreshError, setRefreshError] = useState<unknown>(null);
  const queue = useQuery({ queryKey: ['memory-review-queue'], queryFn: api.memoryReviewQueue });
  const publish = useMutation({
    mutationFn: ({ id, decision }: { id: string; decision: 'Approve' | 'Reject' }) => api.publishMemory(id, decision, reviewer.trim(), note.trim()),
    onSuccess: (_result, variables) => {
      setPublishedClaimIds(current => new Set(current).add(variables.id));
      setPending(null);
      setNote('');
      setRefreshError(null);
      void Promise.resolve().then(onChanged).catch(setRefreshError);
    }
  });
  if (queue.isLoading) return <LocalizedLoadingState />;
  if (queue.error) return <LocalizedErrorState error={queue.error} />;

  const claims = queue.data ?? [];
  const reviewError = localizedRequiredTextError(reviewer, t('memoryPage.reviewer'), t)
    ?? localizedSpecificTextError(note, t('common.reason'), localizedGenericReasonDefaults(t), t);
  const openReview = (claim: Claim, decision: 'Approve' | 'Reject') => {
    if (!canManage || publishedClaimIds.has(claim.id)) return;
    setRefreshError(null);
    setPending({ claim, decision });
    setNote('');
  };
  const publishFeedback = <LocalizedMutationFeedback mutation={publish} successMessage={t('memoryPage.publicationReviewRecorded')} />;
  return (
    <Stack spacing={2}>
      <SectionHeader title={t('memoryPage.publicationReviewQueue')} action={<StatusChip label={format.number(claims.length)} tone={claims.length > 0 ? 'warning' : 'neutral'} />} />
      {pending === null ? publishFeedback : null}
      {refreshError ? <LocalizedErrorState error={refreshError} /> : null}
      {!claims.length ? <EmptyState title={t('memoryPage.noCandidateClaims')} compact /> : claims.map(claim => {
        const published = publishedClaimIds.has(claim.id);
        return (
          <Card
            key={claim.id}
            headingLevel="h3"
            padding="small"
            title={t('memoryPage.claimVersion', { scope: domainLabel(claim.scope), version: format.number(toFiniteNumber(claim.version)) })}
            description={t('memoryPage.sourceAuthorConfidence', { value0: claim.sourceRef, value1: claim.author ?? t('common.unknown'), value2: format.number(toFiniteNumber(claim.confidence)) })}
            action={<Stack direction="row" spacing={0.5} sx={{ flexWrap: 'wrap', justifyContent: 'flex-end' }}>
              <StatusChip label={domainLabel(claim.scope)} tone="info" />
              <StatusChip label={domainLabel(claim.verified ? 'Validated' : 'ReadyForReview')} tone={claim.verified ? 'success' : 'warning'} />
              <FreshnessBadge freshness="unknown" label={t('common.freshness.unknown')} />
            </Stack>}
          >
            <Stack spacing={1.25}>
              <Text variant="bodyStrong">{claim.content}</Text>
              <Stack direction="row" wrap spacing={1}>
                <Button size="small" disabled={!canManage || publish.isPending || published} onClick={() => openReview(claim, 'Approve')}>{t('common.publish')}</Button>
                <Button tone="danger" size="small" disabled={!canManage || publish.isPending || published} onClick={() => openReview(claim, 'Reject')}>{t('common.reject')}</Button>
              </Stack>
            </Stack>
          </Card>
        );
      })}
      <ConfirmDialog
        open={pending !== null}
        title={pending?.decision === 'Reject' ? t('common.reject') : t('common.publish')}
        description={pending ? `${pending.claim.content}\n${pending.claim.sourceRef}` : undefined}
        confirmLabel={pending?.decision === 'Reject' ? t('common.reject') : t('common.publish')}
        cancelLabel={t('common.cancel')}
        tone={pending?.decision === 'Reject' ? 'danger' : 'primary'}
        loading={publish.isPending}
        onConfirm={() => { if (canManage && pending && !publishedClaimIds.has(pending.claim.id) && !reviewError && !publish.isPending) publish.mutate({ id: pending.claim.id, decision: pending.decision }); }}
        onClose={() => { if (!publish.isPending) setPending(null); }}
      >
        <Stack spacing={2}>
          <FormField label={t('memoryPage.reviewer')}><TextInput value={reviewer} onChange={setReviewer} disabled={publish.isPending} /></FormField>
          <FormField label={t('common.reason')} error={reviewError ?? undefined}><TextInput value={note} onChange={setNote} multiline minRows={2} disabled={publish.isPending} /></FormField>
          {reviewError ? <Text color="error">{reviewError}</Text> : null}
          {publishFeedback}
        </Stack>
      </ConfirmDialog>
    </Stack>
  );
}
