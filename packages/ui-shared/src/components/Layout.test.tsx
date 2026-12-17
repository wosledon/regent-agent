import { render } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { ContentContainer, Grid } from './Layout';

describe('Grid', () => {
  it('treats a fragment as separate grid items', () => {
    const { container } = render(
      <Grid columns={4}>
        <>
          <div data-testid="metric-a" />
          <div data-testid="metric-b" />
          <div data-testid="metric-c" />
        </>
        <div data-testid="metric-d" />
      </Grid>
    );

    expect(container.querySelectorAll('[data-testid^="metric-"]')).toHaveLength(4);
    expect(container.querySelector('[data-testid="metric-a"]')?.parentElement).toHaveStyle({ display: 'grid' });
  });

  it('applies page gutters once when a page nests a container inside the shell', () => {
    const { container } = render(
      <ContentContainer>
        <ContentContainer>
          <div data-testid="page-content" />
        </ContentContainer>
      </ContentContainer>
    );

    expect(container.querySelectorAll('.MuiStack-root')).toHaveLength(1);
  });
});
