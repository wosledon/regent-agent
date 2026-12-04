export type ProjectStage =
  | 'Proposed'
  | 'Approved'
  | 'Active'
  | 'Paused'
  | 'BriefReady'
  | 'Building'
  | 'Verifying'
  | 'Releasing'
  | 'Live'
  | 'Iterating'
  | 'Completed'
  | 'Cancelled'
  | 'Terminated';

const projectTransitions: Record<ProjectStage, readonly ProjectStage[]> = {
  Proposed: ['Approved', 'Cancelled'],
  Approved: ['Active', 'Cancelled'],
  Active: ['Paused', 'Completed', 'Cancelled'],
  Paused: ['Active', 'Cancelled'],
  BriefReady: ['Approved', 'Cancelled'],
  Building: ['Live', 'Cancelled'],
  Verifying: ['Live', 'Cancelled'],
  Releasing: ['Live', 'Cancelled'],
  Live: ['Completed', 'Cancelled'],
  Iterating: ['Completed', 'Cancelled'],
  Completed: [],
  Cancelled: [],
  Terminated: []
};

export function validProjectTransitions(currentStage: string): string[] {
  return [...(projectTransitions[currentStage as ProjectStage] ?? [])];
}

export function requiresTransitionEvidence(stage: string): boolean {
  return stage === 'Completed' || stage === 'Cancelled';
}
