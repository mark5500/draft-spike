import type { DraftCommand, SessionKind } from '../api/generated/schemas.zod'

// Small builders so call sites only name what they change. On update commands the backend
// treats null as "leave unchanged", and every property must be present.

const TRACK_COLORS = ['#2563eb', '#db2777', '#059669', '#d97706', '#7c3aed', '#0891b2']

export const cmd = {
  updateEvent: (change: { name?: string; dayStart?: string; dayEnd?: string }): DraftCommand => ({
    type: 'updateEvent',
    name: change.name ?? null,
    dayStart: change.dayStart ?? null,
    dayEnd: change.dayEnd ?? null,
  }),

  addRoom: (): DraftCommand => ({ type: 'addRoom', name: '', capacity: 0 }),
  updateRoom: (roomId: string, change: { name?: string; capacity?: number }): DraftCommand => ({
    type: 'updateRoom',
    roomId,
    name: change.name ?? null,
    capacity: change.capacity ?? null,
  }),
  removeRoom: (roomId: string): DraftCommand => ({ type: 'removeRoom', roomId }),

  addTrack: (existing: number): DraftCommand => ({
    type: 'addTrack',
    name: '',
    color: TRACK_COLORS[existing % TRACK_COLORS.length],
  }),
  updateTrack: (trackId: string, change: { name?: string; color?: string }): DraftCommand => ({
    type: 'updateTrack',
    trackId,
    name: change.name ?? null,
    color: change.color ?? null,
  }),
  removeTrack: (trackId: string): DraftCommand => ({ type: 'removeTrack', trackId }),

  addSpeaker: (): DraftCommand => ({ type: 'addSpeaker', name: '', company: null }),
  updateSpeaker: (speakerId: string, change: { name?: string; company?: string }): DraftCommand => ({
    type: 'updateSpeaker',
    speakerId,
    name: change.name ?? null,
    company: change.company ?? null,
  }),
  removeSpeaker: (speakerId: string): DraftCommand => ({ type: 'removeSpeaker', speakerId }),

  addSession: (): DraftCommand => ({
    type: 'addSession',
    title: '',
    kind: 'talk',
    trackId: null,
    roomId: null,
    start: null,
    durationMinutes: 45,
    expectedAttendance: 0,
    speakerIds: [],
  }),
  updateSession: (
    sessionId: string,
    change: { title?: string; kind?: SessionKind; durationMinutes?: number; expectedAttendance?: number },
  ): DraftCommand => ({
    type: 'updateSession',
    sessionId,
    title: change.title ?? null,
    kind: change.kind ?? null,
    durationMinutes: change.durationMinutes ?? null,
    expectedAttendance: change.expectedAttendance ?? null,
  }),
  /** Sets room and start exactly; empty means unscheduled. */
  scheduleSession: (sessionId: string, roomId: string | null, start: string | null): DraftCommand => ({
    type: 'scheduleSession',
    sessionId,
    roomId: roomId || null,
    start: start || null,
  }),
  setSessionTrack: (sessionId: string, trackId: string | null): DraftCommand => ({
    type: 'setSessionTrack',
    sessionId,
    trackId: trackId || null,
  }),
  setSessionSpeakers: (sessionId: string, speakerIds: string[]): DraftCommand => ({
    type: 'setSessionSpeakers',
    sessionId,
    speakerIds,
  }),
  removeSession: (sessionId: string): DraftCommand => ({ type: 'removeSession', sessionId }),
}
