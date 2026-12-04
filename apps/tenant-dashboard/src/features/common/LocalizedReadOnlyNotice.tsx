import { useTranslation } from 'react-i18next';
import { LocalizedPermissionDenied } from './LocalizedPermissionDenied';

export function LocalizedReadOnlyNotice({ description }: { description?: string }) {
  const { t } = useTranslation();
  return <LocalizedPermissionDenied compact description={description ?? t('access.readOnly.description')} />;
}
