import { describe, expect, it } from 'vitest';
import { requiresTransitionEvidence, validProjectTransitions, type ProjectStage } from './projectStages';

const transitionCases: Array<[ProjectStage, ProjectStage[]]> = [
  ['Proposed', ['Approved', 'Cancelled']],
  ['Approved', ['Active', 'Cancelled']],
  ['Active', ['Paused', 'Completed', 'Cancelled']],
  ['Paused', ['Active', 'Cancelled']],
  ['BriefReady', ['Approved', 'Cancelled']],
  ['Building', ['Live', 'Cancelled']],
  ['Verifying', ['Live', 'Cancelled']],
  ['Releasing', ['Live', 'Cancelled']],
  ['Live', ['Completed', 'Cancelled']],
  ['Iterating', ['Completed', 'Cancelled']],
  ['Completed', []],
  ['Cancelled', []],
  ['Terminated', []]
];

describe('project stage transitions', () => {
  it.each(transitionCases)('mirrors the backend transition table for %s', (stage, expected) => {
    expect(validProjectTransitions(stage)).toEqual(expected);
  });

  it.each(transitionCases)('requires evidence only for terminal Completed or Cancelled transitions from %s', stage => {
    expect(requiresTransitionEvidence(stage)).toBe(stage === 'Completed' || stage === 'Cancelled');
  });

  it('returns no transitions for an unknown stage', () => {
    expect(validProjectTransitions('Unknown')).toEqual([]);
    expect(requiresTransitionEvidence('Unknown')).toBe(false);
  });
});
