import { useCallback, useEffect, useRef } from 'react'
import { zodResolver } from '@hookform/resolvers/zod'
import { useForm } from 'react-hook-form'
import type { Path } from 'react-hook-form'
import type { Draft } from '../api/generated/schemas.zod'
import { GROUPS, ScheduleForm, diffForm, getPath, leafPaths, sameValue, toForm } from './form'
import type { SchedulePatch } from './form'
import type { PatchResult } from './useDraftSession'

/** How long after the last edit before it is saved. Leaving a field saves straight away. */
const SAVE_DELAY_MS = 500

/** Error type for a business-rule problem the backend reported on the saved draft. */
const PROBLEM = 'problem'
/** Error type for a value the backend refused to save at all. */
const REFUSED = 'refused'

type FormPath = Path<ScheduleForm>

/**
 * An ordinary React Hook Form that stays in step with a draft held by the backend. Inputs are
 * registered as in any other form and read their errors from the form state; nothing else on the
 * page needs to know the draft exists.
 *
 * - Backend -> form: when a new revision arrives, every field the user is not in the middle of
 *   editing takes the backend's value, and the backend's problems become the fields' errors.
 * - Form -> backend: shortly after any edit, the fields that differ from the backend are sent as
 *   one patch. Fields that fail the Zod schema are left out until they are fixed.
 */
export function useDraftForm(draft: Draft, patch: (patch: SchedulePatch) => Promise<PatchResult>) {
  const form = useForm<ScheduleForm>({
    resolver: zodResolver(ScheduleForm),
    defaultValues: toForm(draft.schedule),
    mode: 'onChange',
  })

  /** The backend's schedule as last seen; what the form is compared against. */
  const base = useRef<{ revision: number; values: ScheduleForm } | null>(null)
  if (base.current === null) base.current = { revision: draft.revision, values: toForm(draft.schedule) }

  /** Values the backend refused (HTTP 400), by path, so they are not sent again as they are. */
  const refused = useRef(new Map<string, unknown>())
  const timer = useRef<number | undefined>(undefined)
  const saving = useRef(false)
  const saveAgain = useRef(false)

  const adopt = useCallback(
    (incoming: Draft) => {
      const before = base.current!
      if (incoming.revision <= before.revision) return
      const next = toForm(incoming.schedule)
      base.current = { revision: incoming.revision, values: next }

      for (const path of leafPaths(next)) {
        const theirs = getPath(next, path)
        const mine = form.getValues(path as FormPath)
        if (sameValue(mine, theirs)) continue
        // Take the backend's value unless the user has an unsaved edit here; that edit is sent
        // when they pause, and the last write wins.
        if (mine === undefined || sameValue(mine, getPath(before.values, path))) {
          form.setValue(path as FormPath, theirs as never)
          form.clearErrors(path as FormPath)
          refused.current.delete(path)
        }
      }
      for (const group of GROUPS) {
        for (const id of Object.keys(before.values[group])) {
          if (!(id in next[group])) form.unregister(`${group}.${id}`)
        }
      }
    },
    [form],
  )

  useEffect(() => adopt(draft), [draft, adopt])

  // The backend's problems are shown as ordinary field errors. A local error on the same field
  // (wrong shape, or a refused value) takes precedence until it is fixed.
  const problemPaths = useRef(new Set<string>())
  useEffect(() => {
    const messages = new Map<string, string[]>()
    for (const problem of draft.problems) {
      if (!problem.field) continue
      const path = problem.entityId ? `${problem.entityType}s.${problem.entityId}.${problem.field}` : `event.${problem.field}`
      if (getPath(base.current!.values, path) === undefined) continue
      messages.set(path, [...(messages.get(path) ?? []), problem.message])
    }
    for (const path of problemPaths.current) {
      if (!messages.has(path) && form.getFieldState(path as FormPath).error?.type === PROBLEM) form.clearErrors(path as FormPath)
    }
    for (const [path, list] of messages) {
      const current = form.getFieldState(path as FormPath).error
      if (!current || current.type === PROBLEM) form.setError(path as FormPath, { type: PROBLEM, message: list.join(' ') })
    }
    problemPaths.current = new Set(messages.keys())
  }, [draft, form])

  const save = useCallback(async () => {
    window.clearTimeout(timer.current)
    if (saving.current) {
      saveAgain.current = true
      return
    }
    saving.current = true
    try {
      do {
        saveAgain.current = false
        const values = form.getValues()
        const invalid = ScheduleForm.safeParse(values).error?.issues.map((issue) => issue.path.join('.')) ?? []
        const skip = (path: string) =>
          invalid.some((bad) => bad === path || bad.startsWith(`${path}.`)) ||
          (refused.current.has(path) && sameValue(refused.current.get(path), getPath(values, path)))

        const edits = diffForm(base.current!.values, values, skip)
        if (edits.paths.length === 0) continue

        const result = await patch(edits.patch)
        if (result.draft) adopt(result.draft)
        if (!result.errors) continue

        // Refused. The backend's error keys are form paths ("rooms.room_ab12.capacity"): show each
        // message on its field, remember the refused values, and send whatever is left.
        const named = Object.keys(result.errors).filter((path) => edits.paths.includes(path))
        for (const path of named.length > 0 ? named : edits.paths) {
          refused.current.set(path, getPath(values, path))
          const message = (result.errors[path] ?? Object.values(result.errors).flat()).join(' ')
          form.setError(path as FormPath, { type: REFUSED, message })
        }
        saveAgain.current = true
      } while (saveAgain.current)
    } finally {
      saving.current = false
    }
  }, [form, patch, adopt])

  useEffect(() => {
    const unsubscribe = form.subscribe({
      formState: { values: true },
      callback: () => {
        window.clearTimeout(timer.current)
        timer.current = window.setTimeout(save, SAVE_DELAY_MS)
      },
    })
    return () => {
      unsubscribe()
      window.clearTimeout(timer.current)
    }
  }, [form, save])

  return { form, save }
}
