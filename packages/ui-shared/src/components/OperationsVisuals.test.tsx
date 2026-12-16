import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { CommandCanvas } from './CommandCanvas';
import { ActivityChart } from './ActivityChart';
import { ProjectRoadmap } from './ProjectRoadmap';

const canvasLabels = { ariaLabel: 'Command map', filterLabel: 'All nodes', fitLabel: 'Fit', zoomInLabel: 'Zoom in', zoomOutLabel: 'Zoom out', emptyLabel: 'No nodes' };

describe('interactive operations visuals', () => {
  it('filters command nodes and exposes their details', async () => {
    render(<CommandCanvas {...canvasLabels}
      nodes={[
        { id: 'p1', label: 'Platform', kind: 'Project', detail: 'Controller', status: 'Active', x: 0, y: 0 },
        { id: 'a1', label: 'Release approval', kind: 'Action', detail: 'Owner', status: 'High', x: 420, y: 0 }
      ]}
      links={[{ source: 'p1', target: 'a1', kind: 'blocks' }]}
      kindLabel={value => value} statusLabel={value => value}
    />);
    await userEvent.click(screen.getByRole('button', { name: 'Project' }));
    expect(screen.queryByRole('button', { name: /Release approval/ })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: /Platform, Controller, Active/ }));
    expect(screen.getByText('Controller')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Zoom in' }));
    expect(screen.getByText('135%')).toBeInTheDocument();
  });

  it('exposes activity values and roadmap rows to keyboard users', async () => {
    render(<ActivityChart ariaLabel="Audit activity" data={[{ date: '2026-12-01', count: 2 }]} formatDate={value => value} formatCount={value => String(value)} />);
    expect(screen.getByRole('button', { name: '2026-12-01: 2' })).toBeInTheDocument();
    render(<ProjectRoadmap ariaLabel="Project roadmap" budgetLabel="Budget" projects={[{ id: 'p1', name: 'Platform', owner: 'Controller', stage: 'Active', health: 'OnTrack', targetAt: '2026-12-20', spentMinor: 60, budgetMinor: 100, currency: 'USD' }]} formatDate={value => value} formatMoney={value => String(value)} formatPercent={value => value === null ? 'N/A' : `${Math.round(value * 100)}%`} healthLabel={value => value} stageLabel={value => value} />);
    expect(screen.getByRole('button', { name: /Platform, OnTrack/ })).toBeInTheDocument();
  });
});
