import { useState } from 'react';
import { Button, Card, CheckboxField, Icon, Stack, Text } from '@regent/ui-shared';

interface RegistrationRecoveryProps {
  codes: ReadonlyArray<string>;
  title: string;
  description: string;
  continueLabel: string;
  acknowledgementLabel: string;
  onContinue: () => void;
}

export function RegistrationRecovery({ codes, title, description, continueLabel, acknowledgementLabel, onContinue }: RegistrationRecoveryProps) {
  const [acknowledged, setAcknowledged] = useState(false);
  return (
    <Stack spacing={2.5}>
      <Stack direction="row" spacing={1.5} alignItems="center"><Icon name="security" tone="primary" /><Text variant="h3">{title}</Text></Stack>
      <Text color="text.secondary">{description}</Text>
      <Card tone="warning" padding="small"><Stack spacing={1}>{codes.map(code => <Text key={code} variant="mono" wrapAnywhere>{code}</Text>)}</Stack></Card>
      <CheckboxField label={acknowledgementLabel} checked={acknowledged} onChange={setAcknowledged} />
      <Button type="button" tone="secondary" disabled={!acknowledged} onClick={onContinue}>{continueLabel}</Button>
    </Stack>
  );
}

interface EmergencyRecoveryProps {
  credential: string;
  title: string;
  description: string;
  continueLabel: string;
  acknowledgementLabel: string;
  onContinue: () => void;
}

export function EmergencyRecovery({ credential, title, description, continueLabel, acknowledgementLabel, onContinue }: EmergencyRecoveryProps) {
  const [acknowledged, setAcknowledged] = useState(false);
  return (
    <Stack spacing={2.5}>
      <Stack direction="row" spacing={1.5} alignItems="center"><Icon name="warning" tone="warning" /><Text variant="h3">{title}</Text></Stack>
      <Text color="text.secondary">{description}</Text>
      <Card tone="warning" padding="small"><Text component="code" block preserveLines wrapAnywhere>{credential}</Text></Card>
      <CheckboxField label={acknowledgementLabel} checked={acknowledged} onChange={setAcknowledged} />
      <Button type="button" disabled={!acknowledged} onClick={onContinue}>{continueLabel}</Button>
    </Stack>
  );
}
