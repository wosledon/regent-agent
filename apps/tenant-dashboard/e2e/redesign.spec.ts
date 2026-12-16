import { expect, test } from '@playwright/test';
import { signInAsDemoOwner } from './support/auth';
import { requireDevelopmentAuth } from './support/externalStack';

requireDevelopmentAuth();

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('regent.ui.locale', 'en-US'));
});

test('command palette, charts and workflow canvas remain usable', async ({ page }, testInfo) => {
  await signInAsDemoOwner(page);
  await expect(page.getByRole('img', { name: /Company command map|公司指挥图/ })).toBeVisible();
  await page.getByRole('button', { name: 'Project', exact: true }).click();
  await expect(page.getByRole('button', { name: /Tenant Dashboard MVP, Project/ })).toBeVisible();
  await page.screenshot({ path: testInfo.outputPath('dashboard-desktop.png'), fullPage: true });

  await page.keyboard.press('Control+k');
  const search = page.getByRole('dialog').getByRole('textbox');
  await expect(search).toBeFocused();
  await search.fill('/budget');
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/\/budget$/);
  await expect(page.getByRole('img', { name: /budget allocation|预算分配/ })).toBeVisible();
  await expect(page.getByRole('button', { name: /Tenant Dashboard MVP: Used/ })).toBeVisible();
  await page.screenshot({ path: testInfo.outputPath('budget-desktop.png'), fullPage: true });

  await page.goto('/projects?view=roadmap');
  await expect(page.getByRole('group', { name: 'Project roadmap' })).toBeVisible();
  await expect(page.getByRole('button', { name: /Tenant Dashboard MVP, At risk/ })).toBeVisible();

  await page.goto('/workflows');
  await page.getByRole('button', { name: 'Start run' }).first().click();
  await expect(page.getByRole('group', { name: /Workflow canvas|工作流画布/ })).toBeVisible();
  await page.screenshot({ path: testInfo.outputPath('workflow-desktop.png'), fullPage: true });

  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/budget');
  await expect(page.getByRole('heading', { name: /Budget & cost|预算与成本/i })).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBeTruthy();
  await page.screenshot({ path: testInfo.outputPath('budget-mobile.png'), fullPage: true });
});
