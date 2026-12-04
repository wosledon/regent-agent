import type { PropsWithChildren } from 'react';
import { useTranslation } from 'react-i18next';
import { ContentContainer, LocaleSwitch, Stack, Text, resolveLocale } from '@regent/ui-shared';
import { OperationsLink } from '../components/OperationsLink';

export function PublicStatusLayout({ children }: PropsWithChildren) {
  const { t, i18n } = useTranslation();
  const locale = resolveLocale(i18n.resolvedLanguage ?? i18n.language);
  return (
    <ContentContainer component="main">
      <Stack direction="row" spacing={2} sx={{ py: 2, alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap' }}>
        <Text variant="h3" component="div">{t('common.productName')}</Text>
        <Stack direction="row" spacing={2} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
          <LocaleSwitch
            value={locale}
            onChange={language => { void i18n.changeLanguage(language); }}
            label={t('auth.localeLabel')}
          />
          <OperationsLink to="/">{t('statusPage.returnToConsole')}</OperationsLink>
        </Stack>
      </Stack>
      {children}
    </ContentContainer>
  );
}
