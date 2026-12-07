import { useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Button, Card, ConfirmDialog, ContentContainer, DetailList, FilterBar, FormField, Grid, Icon,
  MetricCard, PageHeader, SectionHeader, SegmentedControl, Select, Stack, StatusChip, Text, TextInput, createUuidV4
} from '@regent/ui-shared';
import { LocalizedDataTable } from '../common/LocalizedDataTable';
import { useTranslation } from 'react-i18next';
import { useTenantFormatting } from '../../hooks/useTenantFormatting';
import { LocalizedErrorState } from '../common/LocalizedErrorState';
import { LocalizedMutationFeedback } from '../common/LocalizedMutationFeedback';
import { LocalizedLoadingState } from '../common/LocalizedLoadingState';
import { LocalizedReadOnlyNotice } from '../common/LocalizedReadOnlyNotice';
import { useTenantPermissions } from '../../hooks/useTenantPermissions';
import { api } from '../../lib/api-client/api';
import {
  localizedCurrencyError, localizedNonNegativeNumberError, localizedPositiveIntegerError, localizedRequiredTextError
} from '../../lib/localizedValidation';
import { useDomainLabels } from '../../lib/domainLabels';
import { toFiniteNumber } from '../../lib/formatting';

type ModelDraftField = 'inputPrice' | 'outputPrice' | 'currency' | 'tier' | 'protocol' | 'bindingVersion' | 'catalogVersion';
interface ModelDraftValue { source: string; value: string }
interface ModelContractTestProps { provider: string; modelId: string }
interface ProviderRow {
  providerId: string;
  provider: string;
  protocol?: string;
  baseUrl?: string;
  modelCount: number;
  status: string;
  connectedAt?: string;
  connected: boolean;
}
const modelProviders = ['Local', 'OpenAI', 'Anthropic'];
const modelProviderKey = (model: { providerId?: string; provider?: string }) =>
  (model.providerId || model.provider || '').toLowerCase();

export function ModelsPage() {
  const format = useTenantFormatting();
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const queryClient = useQueryClient();
  const { canWriteTenant, runWrite } = useTenantPermissions();
  const writeDisabled = !canWriteTenant;
  const pool = useQuery({ queryKey: ['model-pool'], queryFn: api.modelPool });
  const models = useMemo(() => pool.data?.catalog ?? [], [pool.data?.catalog]);
  const [requestedProvider, setRequestedProvider] = useState<string | null>(null);
  const [requestedModelId, setRequestedModelId] = useState('');
  const [employeeId, setEmployeeId] = useState('');
  const [reasoning, setReasoning] = useState('medium');
  const [contractTestRevision, setContractTestRevision] = useState(0);
  const [addProvider, setAddProvider] = useState('OpenAI');
  const [addModelId, setAddModelId] = useState('');
  const [addVersion, setAddVersion] = useState('1');
  const [addProtocol, setAddProtocol] = useState('OpenAI');
  const [addCurrency, setAddCurrency] = useState('USD');
  const [deleteTarget, setDeleteTarget] = useState<{ provider: string; modelId: string } | null>(null);
  const [disconnectTarget, setDisconnectTarget] = useState<{ providerId: string; providerName: string } | null>(null);
  const [removeModelsTarget, setRemoveModelsTarget] = useState<{ providerId: string; providerName: string; modelCount: number } | null>(null);
  const [unbindTarget, setUnbindTarget] = useState<{ employeeId: string } | null>(null);
  const [view, setView] = useState<'catalog' | 'providers' | 'bindings' | 'events'>('catalog');
  const employees = useQuery({ queryKey: ['employees'], queryFn: api.employees, enabled: view === 'bindings' });
  const [catalogSearch, setCatalogSearch] = useState('');
  const [providerToConnect, setProviderToConnect] = useState('');
  const [providerApiKey, setProviderApiKey] = useState('');
  const [catalogProviderFilter, setCatalogProviderFilter] = useState('all');
  const [catalogPage, setCatalogPage] = useState(0);
  const importedProviders = useMemo(() => {
    const providers = new Map<string, string>();
    for (const model of models) providers.set(modelProviderKey(model), model.provider ?? modelProviderKey(model));
    return [...providers].map(([value, label]) => ({ value, label })).sort((left, right) => left.label.localeCompare(right.label));
  }, [models]);
  const visibleModels = useMemo(() => {
    const term = catalogSearch.trim().toLowerCase();
    return models.filter(model =>
      (catalogProviderFilter === 'all' || modelProviderKey(model) === catalogProviderFilter)
      && (!term || `${model.provider ?? ''} ${model.modelId ?? ''}`.toLowerCase().includes(term)));
  }, [catalogProviderFilter, catalogSearch, models]);
  const catalogPageSize = 20;
  const catalogPageCount = Math.max(1, Math.ceil(visibleModels.length / catalogPageSize));
  const safeCatalogPage = Math.min(catalogPage, catalogPageCount - 1);
  const pagedModels = visibleModels.slice(safeCatalogPage * catalogPageSize, (safeCatalogPage + 1) * catalogPageSize);
  const [dirtyFields, setDirtyFields] = useState<Partial<Record<ModelDraftField, ModelDraftValue>>>({});
  const selected = requestedProvider === null
    ? models[0] ?? null
    : models.find(model => model.provider === requestedProvider && model.modelId === requestedModelId) ?? null;
  const provider = selected?.provider ?? requestedProvider ?? '';
  const modelId = selected?.modelId ?? requestedModelId;
  const selectedKey = selected ? `${selected.provider ?? ''}:${selected.modelId ?? ''}` : '';
  const contractTestKey = JSON.stringify([provider, modelId, selected?.version ?? null, selected !== null, contractTestRevision]);
  const draftValue = (field: ModelDraftField, serverValue: string) => dirtyFields[field]?.value ?? serverValue;
  const inputPrice = draftValue('inputPrice', selected?.inputPricePerMillion == null ? '' : String(selected.inputPricePerMillion));
  const outputPrice = draftValue('outputPrice', selected?.outputPricePerMillion == null ? '' : String(selected.outputPricePerMillion));
  const currency = draftValue('currency', selected?.currency ?? '');
  const tier = draftValue('tier', selected?.tier ?? 'Unassigned');
  const protocol = draftValue('protocol', selected?.protocol ?? 'Local');
  const bindingVersion = draftValue('bindingVersion', selected?.version ?? '');
  const catalogVersion = draftValue('catalogVersion', selected?.version ?? '');
  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['model-pool'] });

  const markDirty = (field: ModelDraftField, value: string) => {
    setDirtyFields(current => ({ ...current, [field]: { source: selectedKey, value } }));
  };
  const selectModel = (nextProvider: string, nextModelId: string) => {
    setRequestedProvider(nextProvider);
    setRequestedModelId(nextModelId);
    setContractTestRevision(current => current + 1);
  };
  const hasForeignDraft = (fields: ModelDraftField[]) => fields.some(field => dirtyFields[field] && dirtyFields[field]!.source !== selectedKey);
  const clearDirtyFields = (...fields: ModelDraftField[]) => setDirtyFields(current => {
    const next = { ...current };
    for (const field of fields) delete next[field];
    return next;
  });
  const resetDraft = () => setDirtyFields({});

  const setPrice = useMutation({
    mutationFn: () => runWrite(() => api.setManualPrice({
      id: createUuidV4(), provider, modelId, inputPricePerMillion: Number(inputPrice),
      outputPricePerMillion: Number(outputPrice), currency: currency.trim(), reason: 'Manual local configuration'
    })),
    onSuccess: async () => {
      clearDirtyFields('inputPrice', 'outputPrice', 'currency');
      await invalidate();
    }
  });
  const assignTier = useMutation({
    mutationFn: () => runWrite(() => api.assignModelTier({ provider, modelId, tier, version: Number(bindingVersion) })),
    onSuccess: async () => {
      clearDirtyFields('tier');
      await invalidate();
    }
  });
  const bind = useMutation({
    mutationFn: () => runWrite(() => api.bindModel({
      employeeId: employeeId.trim(), provider, modelId, version: bindingVersion, protocol, reasoningEffort: reasoning, status: 'Active'
    })),
    onSuccess: async () => {
      setEmployeeId('');
      clearDirtyFields('bindingVersion', 'protocol');
      await invalidate();
    }
  });
  const addModel = useMutation({
    mutationFn: () => runWrite(() => api.addModel({
      provider: addProvider, modelId: addModelId.trim(), version: addVersion.trim(), protocol: addProtocol,
      priceState: 'Unpriced', inputPricePerMillion: null, outputPricePerMillion: null,
      currency: addCurrency.trim(), tier: 'Unassigned', source: 'manual-catalog'
    })),
    onSuccess: async () => {
      const addedProvider = addProvider;
      const addedModelId = addModelId.trim();
      setAddModelId('');
      setRequestedProvider(addedProvider);
      setRequestedModelId(addedModelId);
      setContractTestRevision(current => current + 1);
      await invalidate();
    }
  });
  const syncCatalog = useMutation({
    mutationFn: () => runWrite(() => api.refreshModelCatalog(new Date().toISOString().slice(0, 10))),
    onSuccess: async () => {
      setContractTestRevision(current => current + 1);
      await invalidate();
    }
  });
  const connectProviderMutation = useMutation({
    mutationFn: () => runWrite(() => api.connectProvider(providerToConnect, providerApiKey.trim())),
    onSuccess: async (data) => {
      const provider = providerToConnect;
      setProviderApiKey('');
      setCatalogSearch('');
      setCatalogPage(0);
      setCatalogProviderFilter(provider);
      const first = data.catalog?.find(model => modelProviderKey(model) === provider);
      if (first?.provider && first.modelId) selectModel(first.provider, first.modelId);
      await invalidate();
    }
  });
  const rotateModel = useMutation({
    mutationFn: ({ provider: modelProvider, modelId: id, version, protocol: modelProtocol }: { provider: string; modelId: string; version: string; protocol: string }) =>
      runWrite(() => api.rotateModel(modelProvider, id, version, modelProtocol)),
    onSuccess: async () => {
      clearDirtyFields('catalogVersion', 'protocol');
      setContractTestRevision(current => current + 1);
      await invalidate();
    }
  });
  const deleteModel = useMutation({
    mutationFn: ({ provider: modelProvider, modelId: id }: { provider: string; modelId: string }) =>
      runWrite(() => api.deleteModel(modelProvider, id)),
    onSuccess: async () => {
      setDeleteTarget(null);
      setContractTestRevision(current => current + 1);
      await invalidate();
    }
  });
  const disconnectProvider = useMutation({
    mutationFn: ({ providerId }: { providerId: string; providerName: string }) =>
      runWrite(() => api.disconnectProvider(providerId)),
    onSuccess: async (_data, target) => {
      setDisconnectTarget(null);
      if (catalogProviderFilter === target.providerId || catalogProviderFilter === target.providerName) setCatalogProviderFilter('all');
      setContractTestRevision(current => current + 1);
      await invalidate();
    }
  });
  const removeProviderModels = useMutation({
    mutationFn: ({ providerId }: { providerId: string; providerName: string; modelCount: number }) =>
      runWrite(() => api.removeProviderModels(providerId)),
    onSuccess: async (_data, target) => {
      setRemoveModelsTarget(null);
      if (catalogProviderFilter === target.providerId || catalogProviderFilter === target.providerName) setCatalogProviderFilter('all');
      await invalidate();
    }
  });
  const unbindEmployee = useMutation({
    mutationFn: ({ employeeId: targetId }: { employeeId: string }) =>
      runWrite(() => api.unbindEmployee(targetId)),
    onSuccess: async () => {
      setUnbindTarget(null);
      await invalidate();
    }
  });
  const draftMutationPending = setPrice.isPending || assignTier.isPending || bind.isPending || addModel.isPending
    || rotateModel.isPending || deleteModel.isPending || disconnectProvider.isPending || unbindEmployee.isPending;
  const deleteFeedback = <LocalizedMutationFeedback mutation={deleteModel} successMessage={t('modelsPage.modelDeleted')} />;
  const disconnectFeedback = <LocalizedMutationFeedback mutation={disconnectProvider} successMessage={t('modelsPage.providerDisconnected')} />;
  const unbindFeedback = <LocalizedMutationFeedback mutation={unbindEmployee} successMessage={t('modelsPage.bindingRemoved')} />;
  const removeModelsFeedback = <LocalizedMutationFeedback mutation={removeProviderModels} successMessage={t('modelsPage.providerModelsRemoved')} />;

  if (pool.isLoading) return <LocalizedLoadingState />;
  if (pool.error) return <LocalizedErrorState error={pool.error} onRetry={() => void pool.refetch()} />;

  const priceError = !selected ? t('modelsPage.selectCatalogModel')
    : hasForeignDraft(['inputPrice', 'outputPrice', 'currency']) ? t('modelsPage.priceForeignDraft')
      : localizedNonNegativeNumberError(inputPrice, t('modelsPage.inputPriceMillion'), t)
        ?? localizedNonNegativeNumberError(outputPrice, t('modelsPage.outputPriceMillion'), t)
        ?? localizedCurrencyError(currency, t);
  const tierError = !selected ? t('modelsPage.selectCatalogModel')
    : hasForeignDraft(['tier', 'bindingVersion']) ? t('modelsPage.tierForeignDraft')
      : !['cheap', 'mid', 'premium'].includes(tier) ? t('modelsPage.selectTier')
        : localizedPositiveIntegerError(bindingVersion, t('common.version'), t);
  const bindingError = !selected ? t('modelsPage.selectCatalogModel')
    : hasForeignDraft(['bindingVersion', 'protocol']) ? t('modelsPage.bindingForeignDraft')
      : selected.priceState?.toLowerCase() !== 'priced' ? t('modelsPage.priceRequiredForBinding')
        : localizedRequiredTextError(employeeId, t('common.employeeID'), t)
          ?? localizedPositiveIntegerError(bindingVersion, t('common.version'), t);
  const addError = localizedRequiredTextError(addModelId, t('modelsPage.modelID'), t)
    ?? localizedPositiveIntegerError(addVersion, t('common.version'), t)
    ?? localizedCurrencyError(addCurrency, t)
    ?? (!modelProviders.includes(addProvider) ? t('modelsPage.supportedProtocol') : null)
    ?? (!modelProviders.includes(addProtocol) ? t('modelsPage.supportedProtocol') : null);
  const rotationError = !selected ? t('modelsPage.selectCatalogModel')
    : hasForeignDraft(['protocol', 'catalogVersion']) ? t('modelsPage.rotationForeignDraft')
      : localizedPositiveIntegerError(catalogVersion, t('common.version'), t)
        ?? (!modelProviders.includes(protocol) ? t('modelsPage.supportedProtocol') : null);
  const foreignDraft = hasForeignDraft(['inputPrice', 'outputPrice', 'currency', 'tier', 'protocol', 'bindingVersion', 'catalogVersion']);
  const providerOptions = models
    .filter(model => catalogProviderFilter === 'all' || modelProviderKey(model) === catalogProviderFilter)
    .map(model => ({ value: `${modelProviderKey(model)}:${model.modelId ?? ''}`, label: model.modelId ?? '' }));
  const selectedModelOption = selected ? `${modelProviderKey(selected)}:${selected.modelId ?? ''}` : '';
  const hasSelectedDraft = (fields: ModelDraftField[]) => fields.some(field => dirtyFields[field]?.source === selectedKey);
  const priceDirty = hasSelectedDraft(['inputPrice', 'outputPrice', 'currency']);
  const tierDirty = hasSelectedDraft(['tier', 'bindingVersion']);
  const bindingDirty = hasSelectedDraft(['bindingVersion', 'protocol']);
  const rotationDirty = hasSelectedDraft(['protocol', 'catalogVersion']);
  const selectedDirty = priceDirty || tierDirty || bindingDirty || rotationDirty;
  const bindings = pool.data?.bindings ?? [];
  const unavailableEvents = pool.data?.unavailableEvents ?? [];
  const providerConnections = pool.data?.providers ?? [];
  const providerCatalog = pool.data?.providerCatalog ?? [];
  const connectableProviders = providerCatalog.filter(provider => provider.supportsOnboarding);
  const providerHasBindings = (providerId: string, providerName: string) =>
    bindings.some(binding => binding.provider === providerName || binding.provider === providerId);
  const providerRows = (() => {
    const rows = new Map<string, ProviderRow>();
    for (const connection of providerConnections) {
      const providerId = connection.providerId || connection.provider || '';
      const catalogCount = models.filter(model => modelProviderKey(model) === providerId).length;
      rows.set(providerId, {
        providerId,
        provider: connection.provider ?? providerId,
        protocol: connection.protocol,
        baseUrl: connection.baseUrl,
        modelCount: catalogCount || (toFiniteNumber(connection.modelCount) ?? 0),
        status: connection.status ?? 'Ready',
        connectedAt: connection.connectedAt,
        connected: true
      });
    }
    for (const model of models) {
      const providerId = modelProviderKey(model);
      if (!providerId || rows.has(providerId)) continue;
      const providerName = model.provider ?? providerId;
      const metadata = providerCatalog.find(provider => provider.id === providerId || provider.name === providerName);
      rows.set(providerId, {
        providerId,
        provider: providerName,
        protocol: metadata?.protocol,
        baseUrl: metadata?.baseUrl,
        modelCount: models.filter(item => modelProviderKey(item) === providerId).length,
        status: 'Models only',
        connected: false
      });
    }
    return [...rows.values()].sort((left, right) => left.provider.localeCompare(right.provider));
  })();
  const blockedProviderCount = providerRows.filter(row => providerHasBindings(row.providerId, row.provider)).length;
  const showProviderModels = (row: ProviderRow) => {
    const providerId = row.providerId || row.provider;
    setCatalogProviderFilter(providerId);
    setCatalogSearch('');
    setCatalogPage(0);
    const first = models.find(model => modelProviderKey(model) === providerId);
    if (first?.provider && first.modelId) selectModel(first.provider, first.modelId);
    setView('catalog');
  };
  const selectedConnectProvider = connectableProviders.find(provider => provider.id === providerToConnect) ?? null;
  const connectableModelCount = toFiniteNumber(selectedConnectProvider?.modelCount) ?? 0;
  const providerKeyError = providerApiKey.trim().length >= 8 ? null : t('modelsPage.providerKeyRequired');
  const unpricedCount = models.filter(model => model.priceState?.toLowerCase() === 'unpriced').length;

  return (
    <ContentContainer>
      <Stack spacing={3}>
        <PageHeader
          title={t('modelsPage.models')}
          description={t('modelsPage.localCatalogSnapshotsManualPricingTieringAndImmutableEmployeeBindings')}
          meta={<StatusChip label={t('modelsPage.modelCatalog')} tone="info" />}
          actions={<Button tone="secondary" onClick={() => { if (canWriteTenant) syncCatalog.mutate(); }} disabled={writeDisabled || syncCatalog.isPending} loading={syncCatalog.isPending}>{t('modelsPage.syncModelsDev')}</Button>}
        />
        <LocalizedMutationFeedback mutation={syncCatalog} successMessage={t('modelsPage.modelsDevCatalogSynced')} />
        {writeDisabled ? <LocalizedReadOnlyNotice /> : null}
        <Grid columns={4}>
          <MetricCard label={t('modelsPage.modelCatalog')} value={format.number(models.length)} icon="model" />
          <MetricCard label={t('modelsPage.employeeBindings')} value={format.number(bindings.length)} icon="people" />
          <MetricCard
            label={t('modelsPage.unavailableModelEvents')}
            value={format.number(unavailableEvents.length)}
            tone={unavailableEvents.length ? 'warning' : 'default'}
            icon="warning"
          />
          <MetricCard
            label={domainLabel('Unpriced')}
            value={format.number(unpricedCount)}
            tone={unpricedCount ? 'warning' : 'default'}
            icon="billing"
          />
        </Grid>

        <SegmentedControl
          value={view}
          onChange={setView}
          ariaLabel={t('modelsPage.workspaceSections')}
          options={[
            { value: 'catalog', label: t('modelsPage.modelCatalog') },
            { value: 'providers', label: t('modelsPage.providers') },
            { value: 'bindings', label: t('modelsPage.employeeBindings') },
            { value: 'events', label: t('modelsPage.unavailableModelEvents') }
          ]}
        />

        {view === 'catalog' ? (
        <Stack spacing={3}>
        <Stack direction="row" spacing={3} wrap alignItems="flex-start">
          <Stack sx={{ flex: '1 1 580px', minWidth: 0 }}>
            <SectionHeader title={t('modelsPage.modelCatalog')} />
            <Card padding="small">
              <FilterBar>
                <Stack sx={{ flex: '1 1 260px' }}>
                  <TextInput value={catalogSearch} onChange={value => { setCatalogSearch(value); setCatalogPage(0); }} placeholder={t('modelsPage.searchCatalog')} startAdornment={<Icon name="search" />} inputProps={{ 'aria-label': t('modelsPage.searchCatalog') }} />
                </Stack>
                <Stack sx={{ flex: '1 1 220px' }}>
                  <Select
                    label={t('common.provider')}
                    value={catalogProviderFilter}
                    disabled={draftMutationPending}
                    onChange={value => {
                      setCatalogProviderFilter(value);
                      setCatalogPage(0);
                      if (value === 'all') return;
                      const first = models.find(model => modelProviderKey(model) === value);
                      if (first) selectModel(first.provider ?? '', first.modelId ?? '');
                    }}
                    options={[{ value: 'all', label: t('modelsPage.allProviders') }, ...importedProviders]}
                  />
                </Stack>
                <Stack sx={{ flex: '1 1 240px' }}>
                  <Select
                    label={t('common.model')}
                    value={selectedModelOption}
                    disabled={draftMutationPending}
                    onChange={value => {
                      const separator = value.indexOf(':');
                      const providerId = separator < 0 ? value : value.slice(0, separator);
                      const id = separator < 0 ? '' : value.slice(separator + 1);
                      const model = models.find(item => modelProviderKey(item) === providerId && item.modelId === id);
                      if (model) selectModel(model.provider ?? '', model.modelId ?? '');
                    }}
                    options={[{ value: '', label: t('modelsPage.selectModel') }, ...providerOptions]}
                  />
                </Stack>
              </FilterBar>
              <LocalizedDataTable
                rows={pagedModels}
                getRowId={row => `${row.provider}:${row.modelId}`}
                density="compact"
                minWidth={760}
                emptyTitle={t('modelsPage.noModelsYet')}
                emptyDescription={t('modelsPage.noModelsDescription')}
                footer={visibleModels.length > catalogPageSize ? (
                  <Stack direction="row" spacing={1.5} alignItems="center" wrap sx={{ justifyContent: 'flex-end', width: '100%' }}>
                    <Text variant="caption">
                      {t('modelsPage.pageRange', {
                        start: safeCatalogPage * catalogPageSize + 1,
                        end: Math.min((safeCatalogPage + 1) * catalogPageSize, visibleModels.length),
                        total: visibleModels.length
                      })}
                    </Text>
                    <Button size="small" tone="neutral" disabled={safeCatalogPage === 0}
                      onClick={() => setCatalogPage(page => Math.max(0, page - 1))}>
                      {t('modelsPage.previousPage')}
                    </Button>
                    <Button size="small" tone="neutral" disabled={safeCatalogPage >= catalogPageCount - 1}
                      onClick={() => setCatalogPage(page => Math.min(catalogPageCount - 1, page + 1))}>
                      {t('modelsPage.nextPage')}
                    </Button>
                  </Stack>
                ) : undefined}
                columns={[
                  { id: 'provider', header: t('common.provider'), render: row => row.provider ?? '' },
                  { id: 'model', header: t('common.model'), render: row => <Text variant="mono">{row.modelId ?? ''}</Text> },
                  { id: 'tier', header: t('modelsPage.tier'), render: row => <StatusChip label={domainLabel(row.tier)} tone="info" /> },
                  { id: 'price', header: t('modelsPage.priceState'), render: row => t('modelsPage.priceStateValue', { state: domainLabel(row.priceState), currency: row.currency ?? '' }) },
                  { id: 'actions', header: t('common.actions'), render: row => {
                    const modelProvider = row.provider ?? '';
                    const id = row.modelId ?? '';
                    const rowSelected = `${modelProvider}:${id}` === selectedKey;
                    return <Stack direction="row" spacing={1} wrap>
                      <Button size="small" tone={rowSelected ? 'secondary' : 'neutral'} disabled={!modelProvider || !id || draftMutationPending} onClick={() => selectModel(modelProvider, id)}>
                        {t('modelsPage.selectModel')}
                      </Button>
                      <Button size="small" tone="danger" disabled={writeDisabled || !modelProvider || !id || draftMutationPending} onClick={() => {
                        if (!canWriteTenant) return;
                        setDeleteTarget({ provider: modelProvider, modelId: id });
                      }}>
                        {t('common.delete')}
                      </Button>
                    </Stack>;
                  } }
                ]}
              />
              {deleteTarget === null ? deleteFeedback : null}
            </Card>

            <Card title={t('modelsPage.addCatalogModel')} headingLevel="h3" padding="small">
              <Grid columns={2}>
                <Select
                  label={t('common.provider')}
                  value={addProvider}
                  disabled={writeDisabled || draftMutationPending}
                  onChange={setAddProvider}
                  options={modelProviders.map(value => ({ value, label: domainLabel(value) }))}
                />
                <FormField label={t('modelsPage.modelID')}>
                  <TextInput value={addModelId} disabled={writeDisabled || draftMutationPending} onChange={setAddModelId} />
                </FormField>
                <FormField label={t('common.version')}>
                  <TextInput value={addVersion} disabled={writeDisabled || draftMutationPending} onChange={setAddVersion} />
                </FormField>
                <Select
                  label={t('modelsPage.protocol')}
                  value={addProtocol}
                  disabled={writeDisabled || draftMutationPending}
                  onChange={setAddProtocol}
                  options={modelProviders.map(value => ({ value, label: domainLabel(value) }))}
                />
                <FormField label={t('common.currency')}>
                  <TextInput value={addCurrency} disabled={writeDisabled || draftMutationPending} onChange={setAddCurrency} />
                </FormField>
              </Grid>
              <Text variant="caption">{t('modelsPage.addCatalogModelDescription')}</Text>
              <Stack direction="row" spacing={1} wrap>
                <Button onClick={() => addModel.mutate()} disabled={writeDisabled || !!addError || draftMutationPending} loading={addModel.isPending}>
                  {t('modelsPage.addModel')}
                </Button>
              </Stack>
              {addError ? <Text color="error">{addError}</Text> : null}
              <LocalizedMutationFeedback mutation={addModel} successMessage={t('modelsPage.catalogModelAdded')} />
            </Card>
          </Stack>

          <Stack sx={{ flex: '1 1 400px', minWidth: 0 }}>
            <Card
              title={selected ? `${domainLabel(selected.provider)} / ${selected.modelId ?? ''}` : t('modelsPage.priceAndTier')}
              headingLevel="h3"
              padding="small"
              action={selectedDirty
                ? <StatusChip label={t('common.domain.draft')} tone="warning" />
                : selected ? <StatusChip label={domainLabel(selected.priceState)} tone={selected.priceState?.toLowerCase() === 'unpriced' ? 'warning' : 'success'} /> : undefined}
            >
              {selected ? (
                <DetailList
                  dense
                  columns={2}
                  items={[
                    { label: t('common.provider'), value: domainLabel(selected.provider) },
                    { label: t('common.model'), value: selected.modelId ?? '', mono: true },
                    { label: t('modelsPage.protocol'), value: domainLabel(selected.protocol) },
                    { label: t('common.version'), value: selected.version ?? '' },
                    { label: t('modelsPage.inputPriceMillion'), value: selected.inputPricePerMillion == null ? '—' : `${format.number(toFiniteNumber(selected.inputPricePerMillion))} ${selected.currency ?? ''}` },
                    { label: t('modelsPage.outputPriceMillion'), value: selected.outputPricePerMillion == null ? '—' : `${format.number(toFiniteNumber(selected.outputPricePerMillion))} ${selected.currency ?? ''}` },
                    { label: t('common.currency'), value: selected.currency ?? '' },
                    { label: t('modelsPage.tier'), value: domainLabel(selected.tier) }
                  ]}
                />
              ) : (
                <Text variant="secondary">{t('modelsPage.selectCatalogModel')}</Text>
              )}

              <SectionHeader title={t('modelsPage.priceAndTier')} action={priceDirty ? <StatusChip label={t('common.domain.draft')} tone="warning" /> : undefined} />
              <Grid columns={2}>
                <FormField label={t('modelsPage.inputPriceMillion')}>
                  <TextInput value={inputPrice} disabled={writeDisabled || draftMutationPending} onChange={value => markDirty('inputPrice', value)} inputProps={{ inputMode: 'decimal' }} />
                </FormField>
                <FormField label={t('modelsPage.outputPriceMillion')}>
                  <TextInput value={outputPrice} disabled={writeDisabled || draftMutationPending} onChange={value => markDirty('outputPrice', value)} inputProps={{ inputMode: 'decimal' }} />
                </FormField>
                <FormField label={t('common.currency')}>
                  <TextInput value={currency} disabled={writeDisabled || draftMutationPending} onChange={value => markDirty('currency', value)} />
                </FormField>
              </Grid>
              <Stack direction="row" spacing={1} wrap>
                <Button onClick={() => setPrice.mutate()} disabled={writeDisabled || !!priceError || draftMutationPending} loading={setPrice.isPending}>
                  {t('modelsPage.saveManualPrice')}
                </Button>
                <Button tone="neutral" onClick={resetDraft} disabled={writeDisabled || !Object.keys(dirtyFields).length || draftMutationPending}>
                  {t('modelsPage.resetDraftToSelectedModel')}
                </Button>
              </Stack>
              {priceError ? <Text color="error">{priceError}</Text> : null}
              <LocalizedMutationFeedback mutation={setPrice} successMessage={t('modelsPage.manualPriceSaved')} />

              <Select
                label={t('modelsPage.tier')}
                value={tier}
                disabled={writeDisabled || draftMutationPending}
                onChange={value => markDirty('tier', value)}
                options={['Unassigned', 'cheap', 'mid', 'premium'].map(value => ({ value, label: domainLabel(value) }))}
              />
              <Stack direction="row" spacing={1} wrap alignItems="center">
                <Button tone="secondary" onClick={() => assignTier.mutate()} disabled={writeDisabled || !!tierError || draftMutationPending} loading={assignTier.isPending}>
                  {t('modelsPage.assignTier')}
                </Button>
                {tierDirty ? <StatusChip label={t('common.domain.draft')} tone="warning" /> : null}
              </Stack>
              {tierError ? <Text color="error">{tierError}</Text> : null}
              <LocalizedMutationFeedback mutation={assignTier} successMessage={t('modelsPage.modelTierSaved')} />

              <SectionHeader title={t('modelsPage.rotate')} action={rotationDirty ? <StatusChip label={t('common.domain.draft')} tone="warning" /> : undefined} />
              <Grid columns={2}>
                <FormField label={t('common.version')}>
                  <TextInput value={catalogVersion} disabled={writeDisabled || draftMutationPending} onChange={value => markDirty('catalogVersion', value)} />
                </FormField>
                <Select
                  label={t('modelsPage.protocol')}
                  value={protocol}
                  disabled={writeDisabled || draftMutationPending}
                  onChange={value => markDirty('protocol', value)}
                  options={modelProviders.map(value => ({ value, label: domainLabel(value) }))}
                />
              </Grid>
              <Button tone="secondary" onClick={() => selected && rotateModel.mutate({ provider, modelId, version: catalogVersion, protocol })} disabled={writeDisabled || !selected || !!rotationError || draftMutationPending} loading={rotateModel.isPending}>
                {t('modelsPage.rotate')}
              </Button>
              {rotationError ? <Text color="error">{rotationError}</Text> : null}
              <LocalizedMutationFeedback mutation={rotateModel} successMessage={t('modelsPage.modelRotationSaved')} />
              {selected ? <ModelContractTest key={contractTestKey} provider={provider} modelId={modelId} /> : null}
            </Card>
          </Stack>
        </Stack>
        </Stack>
        ) : null}

        {view === 'providers' ? (
        <Stack spacing={3}>
          <SectionHeader
            title={t('modelsPage.providers')}
            action={<StatusChip label={format.number(providerRows.length)} tone="neutral" />}
          />
          <Card padding="small">
            <LocalizedDataTable
              rows={providerRows}
              getRowId={row => row.providerId}
              density="compact"
              minWidth={860}
              emptyTitle={t('modelsPage.noProviders')}
              emptyDescription={t('modelsPage.noProvidersDescription')}
              columns={[
                { id: 'provider', header: t('common.provider'), render: row => <Stack spacing={0.25} sx={{ minWidth: 0 }}><Text variant="bodyStrong">{row.provider}</Text><Text variant="mono" sx={{ overflowWrap: 'anywhere' }}>{row.baseUrl ?? ''}</Text></Stack> },
                { id: 'protocol', header: t('modelsPage.protocol'), render: row => row.protocol ? domainLabel(row.protocol) : t('common.notAvailable') },
                { id: 'models', header: t('modelsPage.models'), render: row => format.number(row.modelCount), numeric: true },
                { id: 'status', header: t('common.status'), render: row => <StatusChip label={row.connected ? domainLabel(row.status) : t('modelsPage.modelsOnly')} tone={row.connected ? (row.status === 'Failed' ? 'warning' : 'success') : 'neutral'} /> },
                { id: 'connected', header: t('modelsPage.connectedAt'), render: row => row.connectedAt ? format.dateTime(row.connectedAt) : t('common.notAvailable') },
                { id: 'actions', header: t('common.actions'), render: row => {
                  const blocked = providerHasBindings(row.providerId, row.provider);
                  return <Stack direction="row" spacing={1} wrap>
                    <Button size="small" tone="neutral" onClick={() => showProviderModels(row)}>{t('modelsPage.viewModels')}</Button>
                    {row.connected ? (
                      <Button size="small" tone="danger" disabled={writeDisabled || blocked || draftMutationPending}
                        onClick={() => {
                          if (!canWriteTenant) return;
                          setDisconnectTarget({ providerId: row.providerId, providerName: row.provider });
                        }}>
                        {t('modelsPage.disconnectProvider')}
                      </Button>
                    ) : (
                      <Button size="small" tone="danger" disabled={writeDisabled || blocked || draftMutationPending}
                        onClick={() => {
                          if (!canWriteTenant) return;
                          setRemoveModelsTarget({ providerId: row.providerId, providerName: row.provider, modelCount: row.modelCount });
                        }}>
                        {t('modelsPage.removeProviderModels')}
                      </Button>
                    )}
                  </Stack>;
                } }
              ]}
            />
            {blockedProviderCount > 0 ? <Text variant="caption" color="text.secondary">{t('modelsPage.providerBindingsBlockDisconnect')}</Text> : null}
            {disconnectTarget === null ? disconnectFeedback : null}
            {removeModelsTarget === null ? removeModelsFeedback : null}
          </Card>
        <Card
          title={t('modelsPage.connectProvider')}
          headingLevel="h2"
          padding="small"
        >
          <Grid columns={2}>
            <Select
              label={t('common.provider')}
              value={providerToConnect}
              disabled={writeDisabled || connectProviderMutation.isPending}
              onChange={setProviderToConnect}
              searchable
              noOptionsText={t('modelsPage.noConnectableProviders')}
              options={connectableProviders.map(provider => ({
                value: provider.id ?? '',
                label: t('modelsPage.providerOption', {
                  name: provider.name ?? provider.id ?? '',
                  count: toFiniteNumber(provider.modelCount) ?? 0
                })
              }))}
            />
            <FormField label={t('modelsPage.providerKey')}>
              <TextInput
                type="password"
                autoComplete="off"
                value={providerApiKey}
                disabled={writeDisabled || connectProviderMutation.isPending}
                onChange={setProviderApiKey}
              />
            </FormField>
          </Grid>
          <Stack direction="row" spacing={1} wrap alignItems="center">
            <Button
              onClick={() => connectProviderMutation.mutate()}
              disabled={writeDisabled || !selectedConnectProvider || !!providerKeyError || connectProviderMutation.isPending}
              loading={connectProviderMutation.isPending}
            >
              {connectableModelCount > 0
                ? t('modelsPage.connectAndImportModels', { count: connectableModelCount })
                : t('modelsPage.connectProvider')}
            </Button>
            <Text variant="caption">{t('modelsPage.providerModelsAvailable', { count: connectableModelCount })}</Text>
          </Stack>
          {providerKeyError && providerApiKey.length > 0 ? <Text color="error">{providerKeyError}</Text> : null}
          <Text variant="caption">{t('modelsPage.connectProviderDescription')}</Text>
          {connectableProviders.length === 0 ? (
            <Stack direction="row" spacing={1} alignItems="center" wrap>
              <Text color="error">{t('modelsPage.syncProvidersFirst')}</Text>
              <Button tone="secondary" size="small" onClick={() => { if (canWriteTenant) syncCatalog.mutate(); }}
                disabled={writeDisabled || syncCatalog.isPending} loading={syncCatalog.isPending}>
                {t('modelsPage.loadProviders')}
              </Button>
            </Stack>
          ) : null}
          {selectedConnectProvider?.baseUrl ? <Text variant="caption">{selectedConnectProvider.baseUrl}</Text> : null}
          <LocalizedMutationFeedback mutation={connectProviderMutation} successMessage={t('modelsPage.providerConnectedSuccess')} />
          {providerConnections.length > 0 ? (
            <Stack direction="row" spacing={1} wrap>
              {providerConnections.map(connection => (
                <StatusChip
                  key={connection.providerId || connection.provider}
                  label={t('modelsPage.providerConnected', { provider: connection.provider ?? connection.providerId ?? '', count: connection.modelCount ?? 0 })}
                  tone={connection.status === 'Failed' ? 'warning' : 'success'}
                />
              ))}
            </Stack>
          ) : null}
        </Card>

        </Stack>
        ) : null}

        {view === 'bindings' ? (
          <Stack spacing={3}>
            <Card title={t('modelsPage.employeeBinding')} headingLevel="h3" padding="small" action={bindingDirty ? <StatusChip label={t('common.domain.draft')} tone="warning" /> : undefined}>
              <Grid columns={2}>
                <Select
                  label={t('common.employeeID')}
                  value={employeeId}
                  disabled={writeDisabled || draftMutationPending || employees.isLoading}
                  onChange={setEmployeeId}
                  searchable
                  loading={employees.isLoading}
                  noOptionsText={t('common.noRecords')}
                  options={[
                    { value: '', label: t('evaluationsPage.selectEmployee') },
                    ...(employees.data ?? []).map(employee => ({
                      value: employee.id,
                      label: `${employee.displayName ?? employee.id} · ${employee.employeeNo ?? ''}`
                    }))
                  ]}
                />
                <FormField label={t('common.version')}>
                  <TextInput value={bindingVersion} disabled={writeDisabled || draftMutationPending} onChange={value => markDirty('bindingVersion', value)} />
                </FormField>
                <Select
                  label={t('modelsPage.protocol')}
                  value={protocol}
                  disabled={writeDisabled || draftMutationPending}
                  onChange={value => markDirty('protocol', value)}
                  options={modelProviders.map(value => ({ value, label: domainLabel(value) }))}
                />
                <Select
                  label={t('modelsPage.reasoningEffort')}
                  value={reasoning}
                  disabled={writeDisabled || draftMutationPending}
                  onChange={setReasoning}
                  options={['low', 'medium', 'high'].map(value => ({ value, label: domainLabel(value) }))}
                />
              </Grid>
              <Button onClick={() => bind.mutate()} disabled={writeDisabled || !!bindingError || draftMutationPending} loading={bind.isPending}>
                {t('modelsPage.bindEmployee')}
              </Button>
              {bindingError ? <Text color="error">{bindingError}</Text> : null}
              <LocalizedMutationFeedback mutation={bind} successMessage={t('modelsPage.employeeBindingSaved')} />
            </Card>
            <Card title={t('modelsPage.employeeBindings')} headingLevel="h3" padding="small">
              <LocalizedDataTable
                rows={bindings}
                getRowId={row => row.employeeId ?? ''}
                density="compact"
                columns={[
                  { id: 'employee', header: t('modelsPage.employee'), render: row => <Text variant="mono">{row.employeeId ?? ''}</Text> },
                  { id: 'model', header: t('common.model'), render: row => `${row.provider ?? ''}/${row.modelId ?? ''}` },
                  { id: 'version', header: t('common.version'), render: row => row.version ?? '', numeric: true },
                  { id: 'status', header: t('common.status'), render: row => <StatusChip label={domainLabel(row.status)} tone="neutral" /> },
                  { id: 'actions', header: t('common.actions'), render: row => <Button size="small" tone="danger"
                    disabled={writeDisabled || draftMutationPending || !row.employeeId}
                    onClick={() => {
                      if (!canWriteTenant || !row.employeeId) return;
                      setUnbindTarget({ employeeId: row.employeeId });
                    }}>{t('modelsPage.removeBinding')}</Button> }
                ]}
              />
              {unbindTarget === null ? unbindFeedback : null}
            </Card>
          </Stack>
        ) : null}

        {view === 'events' ? (
          <Card title={t('modelsPage.unavailableModelEvents')} headingLevel="h3" padding="small">
            <LocalizedDataTable
              rows={unavailableEvents}
              getRowId={row => row.id ?? ''}
              density="compact"
              columns={[
                { id: 'model', header: t('common.model'), render: row => `${row.provider ?? ''}/${row.modelId ?? ''}` },
                { id: 'failures', header: t('modelsPage.failures'), render: row => format.number(toFiniteNumber(row.consecutiveFailures)), numeric: true },
                { id: 'escalation', header: t('modelsPage.escalation'), render: row => domainLabel(row.escalation) },
                { id: 'detected', header: t('modelsPage.detected'), render: row => format.dateTime(row.detectedAt) }
              ]}
            />
          </Card>
        ) : null}

        {foreignDraft ? <Text color="error">{t('modelsPage.someDraftFieldsStillContainEditsFromAnotherModelTheyArePreservedButRelat')}</Text> : null}

        <ConfirmDialog
          open={deleteTarget !== null}
          title={t('common.delete')}
          description={deleteTarget ? t('modelsPage.confirmDelete', deleteTarget) : undefined}
          confirmLabel={t('common.delete')}
          cancelLabel={t('common.cancel')}
          tone="danger"
          loading={deleteModel.isPending}
          requireText={deleteTarget ? `${deleteTarget.provider}/${deleteTarget.modelId}` : undefined}
          requireTextLabel={deleteTarget ? t('common.typeToConfirm', { value: `${deleteTarget.provider}/${deleteTarget.modelId}` }) : undefined}
          onConfirm={() => {
            if (!canWriteTenant || !deleteTarget || deleteModel.isPending) return;
            deleteModel.mutate(deleteTarget);
          }}
          onClose={() => {
            if (!deleteModel.isPending) setDeleteTarget(null);
          }}
        >
          {deleteFeedback}
        </ConfirmDialog>
        <ConfirmDialog
          open={disconnectTarget !== null}
          title={t('modelsPage.disconnectProvider')}
          description={disconnectTarget ? t('modelsPage.confirmDisconnectProvider', { provider: disconnectTarget.providerName }) : undefined}
          confirmLabel={t('modelsPage.disconnectProvider')}
          cancelLabel={t('common.cancel')}
          tone="danger"
          loading={disconnectProvider.isPending}
          onConfirm={() => {
            if (!canWriteTenant || !disconnectTarget || disconnectProvider.isPending) return;
            disconnectProvider.mutate(disconnectTarget);
          }}
          onClose={() => {
            if (!disconnectProvider.isPending) setDisconnectTarget(null);
          }}
        >
          {disconnectFeedback}
        </ConfirmDialog>
        <ConfirmDialog
          open={removeModelsTarget !== null}
          title={t('modelsPage.removeProviderModels')}
          description={removeModelsTarget ? t('modelsPage.confirmRemoveProviderModels', { provider: removeModelsTarget.providerName, count: removeModelsTarget.modelCount }) : undefined}
          confirmLabel={t('modelsPage.removeProviderModels')}
          cancelLabel={t('common.cancel')}
          tone="danger"
          loading={removeProviderModels.isPending}
          onConfirm={() => {
            if (!canWriteTenant || !removeModelsTarget || removeProviderModels.isPending) return;
            removeProviderModels.mutate(removeModelsTarget);
          }}
          onClose={() => {
            if (!removeProviderModels.isPending) setRemoveModelsTarget(null);
          }}
        >
          {removeModelsFeedback}
        </ConfirmDialog>
        <ConfirmDialog
          open={unbindTarget !== null}
          title={t('modelsPage.removeBinding')}
          description={unbindTarget ? t('modelsPage.confirmRemoveBinding', { employeeId: unbindTarget.employeeId }) : undefined}
          confirmLabel={t('modelsPage.removeBinding')}
          cancelLabel={t('common.cancel')}
          tone="danger"
          loading={unbindEmployee.isPending}
          onConfirm={() => {
            if (!canWriteTenant || !unbindTarget || unbindEmployee.isPending) return;
            unbindEmployee.mutate(unbindTarget);
          }}
          onClose={() => {
            if (!unbindEmployee.isPending) setUnbindTarget(null);
          }}
        >
          {unbindFeedback}
        </ConfirmDialog>
      </Stack>
    </ContentContainer>
  );
}

function ModelContractTest({ provider, modelId }: ModelContractTestProps) {
  const { t } = useTranslation();
  const { canWriteTenant, runWrite } = useTenantPermissions();
  const test = useMutation({ mutationFn: () => runWrite(() => api.testModel(provider, modelId)) });
  return <>
    <Button tone="neutral" onClick={() => {
      if (canWriteTenant) test.mutate();
    }} disabled={!canWriteTenant || test.isPending} loading={test.isPending}>{t('modelsPage.testLocalContract')}</Button>
    {test.isSuccess && test.data.provider === provider && test.data.modelId === modelId
      ? <StatusChip label={t(test.data.supported ? 'modelsPage.contractSupported' : 'modelsPage.contractUnsupported')} tone={test.data.supported ? 'success' : 'error'} />
      : null}
    <LocalizedMutationFeedback mutation={test} showSuccess={false} />
  </>;
}
