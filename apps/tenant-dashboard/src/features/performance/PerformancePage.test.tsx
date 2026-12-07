import { screen } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { renderPage } from '../../test/renderPage';
import type { SessionSummary } from '../../app/AuthContext';
import { makeSessionSummary } from '../../test/authSession';
import { PerformancePage } from './PerformancePage';

const authMocks = vi.hoisted(() => ({ session: null as SessionSummary | null }));
const apiMocks = vi.hoisted(() => ({ kpis: vi.fn() }));
vi.mock('../../lib/api-client/api', () => ({ api: apiMocks }));
vi.mock('../../app/useAuth', () => ({ useAuth: () => authMocks }));

beforeEach(() => {
  Object.values(apiMocks).forEach(mock => mock.mockReset());
  authMocks.session = makeSessionSummary();
});

describe('PerformancePage KPI target consistency', () => {
  it('uses authoritative status before numeric targets in both summary and rows', async () => {
    apiMocks.kpis.mockResolvedValue([
      { id: 'kpi-1', metricKey: 'authoritative-hit', subjectType: 'Agent', subjectId: 'agent-1', value: '10', target: '>=100', status: 'On track' },
      { id: 'kpi-2', metricKey: 'authoritative-miss', subjectType: 'Agent', subjectId: 'agent-2', value: '100', target: '>=1', status: 'Off track' },
      { id: 'kpi-3', metricKey: 'numeric-hit', subjectType: 'Agent', subjectId: 'agent-3', value: '5', target: '>=5', status: 'Unknown' }
    ]);

    renderPage(<PerformancePage />);

    expect(await screen.findByText('authoritative-hit')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Actions & appeals' })).toHaveAttribute('href', '/performance/actions');
    expect(screen.getByText('2')).toBeInTheDocument();
    expect(screen.getAllByText('Yes')).toHaveLength(2);
    expect(screen.getAllByText('No')).toHaveLength(1);
  });
});
