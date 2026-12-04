import * as z from 'zod'
import { Room, Schedule, Session, Speaker, Track } from '../api/generated/schemas.zod'

/**
 * The shape React Hook Form works with. It is the backend's Schedule with each list turned into
 * a record keyed by entity id, so a field's path ("sessions.ses_ab12.title") stays the same when
 * something is inserted or removed above it - by this tab, another tab, or the agent.
 * Built from the generated schemas, so it follows the backend's types.
 */
export const ScheduleForm = z.object({
  event: Schedule.pick({ name: true, dayStart: true, dayEnd: true }),
  rooms: z.record(z.string(), Room),
  tracks: z.record(z.string(), Track),
  speakers: z.record(z.string(), Speaker),
  sessions: z.record(z.string(), Session),
})

export type ScheduleForm = z.infer<typeof ScheduleForm>

const byId = <T extends { id: string }>(items: T[]): Record<string, T> =>
  Object.fromEntries(items.map((item) => [item.id, item]))

export function toForm(schedule: Schedule): ScheduleForm {
  return {
    event: { name: schedule.name, dayStart: schedule.dayStart, dayEnd: schedule.dayEnd },
    rooms: byId(schedule.rooms),
    tracks: byId(schedule.tracks),
    speakers: byId(schedule.speakers),
    sessions: byId(schedule.sessions),
  }
}

export type EntityRef =
  | { type: 'event' }
  | { type: 'room' | 'track' | 'speaker' | 'session'; id: string }

/** The id the backend uses for an entity in problems and change attribution. */
export const entityKey = (entity: EntityRef) => (entity.type === 'event' ? 'event' : entity.id)

export const fieldPath = (entity: EntityRef, field: string) =>
  entity.type === 'event' ? `event.${field}` : `${entity.type}s.${entity.id}.${field}`

export function getPath(source: unknown, path: string): unknown {
  return path.split('.').reduce<unknown>(
    (value, key) => (value !== null && typeof value === 'object' ? (value as Record<string, unknown>)[key] : undefined),
    source,
  )
}

/** Every field path in the form, e.g. "event.name" and "sessions.ses_ab12.title". Arrays count as one field. */
export function leafPaths(form: ScheduleForm): string[] {
  const paths = Object.keys(form.event).map((field) => `event.${field}`)
  for (const group of ['rooms', 'tracks', 'speakers', 'sessions'] as const) {
    for (const [id, entity] of Object.entries(form[group])) {
      for (const field of Object.keys(entity)) paths.push(`${group}.${id}.${field}`)
    }
  }
  return paths
}

/** Whether a form value and a server value mean the same thing ("" and null both mean empty). */
export function sameValue(a: unknown, b: unknown): boolean {
  const normalise = (v: unknown) => (v === '' || v === undefined ? null : v)
  return JSON.stringify(normalise(a)) === JSON.stringify(normalise(b))
}
