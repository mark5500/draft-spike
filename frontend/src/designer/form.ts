import * as z from 'zod'
import { Room, Schedule, Session, Speaker, Track } from '../api/generated/schemas.zod'

// The only wrong-shaped input a user can produce here is a non-number in a number box.
z.config({
  customError: (issue) =>
    issue.code === 'invalid_type' && (issue.expected === 'number' || issue.expected === 'int')
      ? 'Enter a whole number.'
      : undefined,
})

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

export const GROUPS = ['rooms', 'tracks', 'speakers', 'sessions'] as const
export type Group = (typeof GROUPS)[number]

/**
 * What is sent to the backend to change a draft: the same shape as the form, holding only what
 * changed. Per entity id: some fields to change them, every field under a new id to add an
 * entity, or null to remove it.
 */
export type SchedulePatch = { event?: Partial<ScheduleForm['event']> } & {
  [G in Group]?: Record<string, Partial<ScheduleForm[G][string]> | null>
}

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

export function getPath(source: unknown, path: string): unknown {
  return path.split('.').reduce<unknown>(
    (value, key) => (value !== null && typeof value === 'object' ? (value as Record<string, unknown>)[key] : undefined),
    source,
  )
}

/** Every field path in the form, e.g. "event.name" and "sessions.ses_ab12.title". Arrays count as one field. */
export function leafPaths(form: ScheduleForm): string[] {
  const paths = Object.keys(form.event).map((field) => `event.${field}`)
  for (const group of GROUPS) {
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

/**
 * The field edits that would bring the backend's schedule in line with the form, as a patch.
 * `skip` leaves a field out (it is invalid, or the backend already refused that value).
 * Only fields of entities the backend has are compared; adding and removing entities are not edits.
 */
export function diffForm(server: ScheduleForm, form: ScheduleForm, skip: (path: string) => boolean) {
  const patch: SchedulePatch = {}
  const paths: string[] = []

  const changedFields = (prefix: string, theirs: object, mine: object | undefined) => {
    const changed: Record<string, unknown> = {}
    for (const [field, value] of Object.entries(theirs)) {
      const path = `${prefix}.${field}`
      const edited = (mine as Record<string, unknown> | undefined)?.[field]
      if (edited === undefined || sameValue(edited, value) || skip(path)) continue
      changed[field] = edited
      paths.push(path)
    }
    return Object.keys(changed).length > 0 ? changed : null
  }

  const event = changedFields('event', server.event, form.event)
  if (event) patch.event = event
  for (const group of GROUPS) {
    for (const [id, entity] of Object.entries(server[group])) {
      const changed = changedFields(`${group}.${id}`, entity, form[group]?.[id])
      if (changed) (patch[group] ??= {})[id] = changed
    }
  }
  return { patch, paths }
}
