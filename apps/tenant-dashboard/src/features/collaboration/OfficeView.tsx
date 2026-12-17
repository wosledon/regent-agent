import {
  Avatar, Button, Card, EmptyState, Icon, Stack, StatusChip, Text
} from '@regent/ui-shared';
import { useTranslation } from 'react-i18next';
import type { CollaborationNode } from '../../lib/domain-types';
import type { CollaborationDisplayNode } from './localizedCollaboration';
import { useDomainLabels } from '../../lib/domainLabels';
import { useTenantFormatting } from '../../hooks/useTenantFormatting';
import { localizedCount } from '../../lib/localizedCount';

interface OfficeViewProps {
  nodes: CollaborationDisplayNode[];
  selectedId?: string | null;
  onSelect: (node: CollaborationNode) => void;
}

interface RoomButtonProps {
  node: CollaborationDisplayNode;
  selected: boolean;
  onSelect: (node: CollaborationNode) => void;
}

function RoomButton({ node, selected, onSelect }: RoomButtonProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useTenantFormatting();
  return (
    <Button
      tone={selected ? 'primary' : 'neutral'}
      onClick={() => onSelect(node)}
      aria-pressed={selected}
      startIcon={<Icon name={node.type === 'Conversation' ? 'messages' : 'projects'} />}
      align="start"
      multiline
      fullWidth
    >
      <Stack spacing={0.25} alignItems="flex-start">
        <Text variant="h3">{node.label}</Text>
        <Text variant="caption">{node.subtitle}</Text>
        <Text variant="caption">{localizedCount(t, format, 'collaborationPage.traceableEvents2', node.activityCount, { status: domainLabel(node.status) })}</Text>
      </Stack>
    </Button>
  );
}

export function OfficeView({ nodes, selectedId, onSelect }: OfficeViewProps) {
  const { t } = useTranslation();
  const domainLabel = useDomainLabels();
  const format = useTenantFormatting();
  const employees = nodes.filter(node => node.type === 'Employee');
  const conversations = nodes.filter(node => node.type === 'Conversation');
  const projects = nodes.filter(node => node.type === 'Project');
  const rooms = new Map<string, CollaborationDisplayNode[]>();
  for (const employee of employees) {
    rooms.set(employee.room, [...(rooms.get(employee.room) ?? []), employee]);
  }
  if (!employees.length) return <EmptyState title={t('collaborationPage.noEmployeesYet')} description={t('collaborationPage.startTheCompanyToOpenTheOffice')} />;

  return (
    <Stack direction="row" wrap spacing={2} alignItems="flex-start">
      <Stack flex="2 1 620px">
        <Card title={t('collaborationPage.officeFloor')} headingLevel="h2" action={<StatusChip label={localizedCount(t, format, 'collaborationPage.employeeCount', employees.length)} tone="info" />}>
          <Stack spacing={2}>
            {[...rooms.entries()].map(([room, members]) => (
              <Stack key={room} spacing={1.5} padding={2} border="all" radius="medium" background="canvas">
                <Stack direction="row" spacing={1} alignItems="center" wrap>
                  <Icon name="organization" tone="secondary" />
                  <Text variant="h3">{room}</Text>
                  <StatusChip label={localizedCount(t, format, 'collaborationPage.seatCount', members.length)} tone="neutral" />
                </Stack>
                <Stack spacing={1}>
                  {members.map(employee => (
                    <Button
                      key={employee.id}
                      tone={selectedId === employee.id ? 'primary' : 'neutral'}
                      onClick={() => onSelect(employee)}
                      startIcon={<Avatar name={employee.label} status={employee.status} size="small" />}
                      align="start"
                      multiline
                      fullWidth
                      aria-pressed={selectedId === employee.id}
                    >
                      <Stack spacing={0.25} alignItems="flex-start">
                        <Stack direction="row" spacing={1} wrap alignItems="center">
                          <Text variant="h3">{employee.label}</Text>
                          <StatusChip label={domainLabel(employee.status)} tone={employee.status === 'Busy' ? 'warning' : employee.status === 'Blocked' ? 'error' : 'success'} />
                        </Stack>
                        <Text variant="caption">{employee.subtitle}</Text>
                        <Text variant="caption">{localizedCount(t, format, 'collaborationPage.traceableEvents2', employee.activityCount, { status: domainLabel(employee.status) })}</Text>
                      </Stack>
                    </Button>
                  ))}
                </Stack>
              </Stack>
            ))}
          </Stack>
        </Card>
      </Stack>
      <Stack spacing={2} flex="1 1 300px">
        <Card title={t('collaborationPage.meetingRooms')} headingLevel="h2" action={<StatusChip label={localizedCount(t, format, 'collaborationPage.groupCount', conversations.length)} tone="warning" />}>
          {conversations.length ? conversations.map(conversation => (
            <RoomButton
              key={conversation.id}
              node={conversation}
              selected={selectedId === conversation.id}
              onSelect={onSelect}
            />
          )) : <EmptyState title={t('collaborationPage.noMeetingRooms')} description={t('collaborationPage.createAGroupToStartASharedConversation')} compact />}
        </Card>
        <Card title={t('collaborationPage.projectRooms')} headingLevel="h2" action={<StatusChip label={localizedCount(t, format, 'collaborationPage.projectCount', projects.length)} tone="success" />}>
          {projects.length ? projects.map(project => (
            <RoomButton
              key={project.id}
              node={project}
              selected={selectedId === project.id}
              onSelect={onSelect}
            />
          )) : <EmptyState title={t('collaborationPage.noProjects')} description={t('collaborationPage.projectWorkWillAppearHere')} compact />}
        </Card>
      </Stack>
    </Stack>
  );
}
