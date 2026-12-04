import { expect, type Page } from '@playwright/test';

export async function signInAsDemoOwner(page: Page) {
  await page.goto('/login');
  const email = page.getByPlaceholder('owner@example.test');
  if (await email.count()) await email.fill('owner@example.test');
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'Regent Autonomous Company' })).toBeVisible();
}