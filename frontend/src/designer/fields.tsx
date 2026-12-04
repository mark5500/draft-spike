import { createContext, useCallback, useContext, useEffect, useId, useRef } from 'react'
import type { ReactNode } from 'react'
import { useFormState, useWatch } from 'react-hook-form'
import type { Path, UseFormReturn } from 'react-hook-form'
import type { DraftCommand, Problem } from '../api/generated/schemas.zod'
import { entityKey, fieldPath, getPath, sameValue } from './form'
import type { EntityRef, ScheduleForm } from './form'
import type { ChangeSource, SendResult } from './useDraftSession'

export type DesignerContextValue = {
  form: UseFormReturn<ScheduleForm>
  /** The latest schedule from the backend, in form shape. */
  server: ScheduleForm
  problems: Problem[]
  highlights: Record<string, { source: ChangeSource; until: number }>
  send: (commands: DraftCommand[]) => Promise<SendResult>
}

export const DesignerContext = createContext<DesignerContextValue | null>(null)

export function useDesigner() {
  const value = useContext(DesignerContext)
  if (!value) throw new Error('useDesigner must be used inside a Designer')
  return value
}

/**
 * Backend problems for an entity. Pass a field name for that field's problems, null for problems
 * about the entity as a whole, or leave it out for all of them.
 */
export function useProblems(entity: EntityRef, field?: string | null): Problem[] {
  const { problems } = useDesigner()
  const id = entity.type === 'event' ? null : entity.id
  return problems.filter(
    (p) => p.entityType === entity.type && p.entityId === id && (field === undefined || p.field === field),
  )
}

export function useHighlight(entity: EntityRef) {
  return useDesigner().highlights[entityKey(entity)] ?? null
}

/**
 * Wires one input to the draft: registers it with React Hook Form, and after the user pauses or
 * leaves the field, checks it against the Zod schema and sends a command if it differs from the
 * backend's value. A rejected command (HTTP 400) is shown on the field it came from.
 */
function useAutosave(
  path: string,
  toCommand: (value: never) => DraftCommand,
  options: { delay: number; valueAsNumber?: boolean },
) {
  const { form, send, server } = useDesigner()
  const name = path as Path<ScheduleForm>
  const timer = useRef<number | undefined>(undefined)
  const latest = useRef({ toCommand, server })
  useEffect(() => {
    latest.current = { toCommand, server }
  })

  const commit = useCallback(async () => {
    window.clearTimeout(timer.current)
    if (!(await form.trigger(name))) return
    const value = form.getValues(name)
    if (sameValue(value, getPath(latest.current.server, path))) return
    const result = await send([latest.current.toCommand(value as never)])
    if (result.errors) {
      form.setError(name, { type: 'server', message: Object.values(result.errors).flat().join(' ') })
    }
  }, [form, name, path, send])

  useEffect(() => () => window.clearTimeout(timer.current), [])

  const registration = form.register(name, options.valueAsNumber ? { valueAsNumber: true } : undefined)
  return {
    commit,
    registration: {
      ...registration,
      onChange: async (event: { target: unknown; type?: unknown }) => {
        await registration.onChange(event)
        window.clearTimeout(timer.current)
        timer.current = window.setTimeout(commit, options.delay)
      },
      onBlur: async (event: { target: unknown; type?: unknown }) => {
        await registration.onBlur(event)
        void commit()
      },
    },
  }
}

function FieldShell(props: {
  entity: EntityRef
  field: string
  label: string
  inputId: string
  className?: string
  /** Shown instead of Zod's wording when the value has the wrong shape. */
  shapeHint?: string
  children: (invalid: boolean, describedBy: string | undefined) => ReactNode
}) {
  const { form } = useDesigner()
  const path = fieldPath(props.entity, props.field)
  const { errors } = useFormState({ control: form.control, name: path as Path<ScheduleForm> })
  const local = getPath(errors, path) as { type?: string; message?: string } | undefined
  const problems = useProblems(props.entity, props.field)

  // Two kinds of message, kept separate on purpose:
  // - local: the value has the wrong shape (Zod) or the backend rejected the command outright;
  // - problems: business rules the backend evaluated on the saved draft.
  const localMessage = local ? (local.type === 'server' ? local.message : (props.shapeHint ?? local.message)) : undefined
  const messagesId = `${props.inputId}-messages`
  const hasMessages = Boolean(localMessage) || problems.length > 0

  return (
    <div className={`field ${props.className ?? ''}`}>
      <label htmlFor={props.inputId}>{props.label}</label>
      {props.children(hasMessages, hasMessages ? messagesId : undefined)}
      {hasMessages && (
        <ul className="field-messages" id={messagesId}>
          {localMessage && <li>{localMessage}</li>}
          {problems.map((problem) => (
            <li key={problem.code + problem.message}>{problem.message}</li>
          ))}
        </ul>
      )}
    </div>
  )
}

type FieldProps<V> = {
  entity: EntityRef
  field: string
  label: string
  className?: string
  toCommand: (value: V) => DraftCommand
}

export function TextField(props: FieldProps<string> & { type?: 'text' | 'time' | 'color'; placeholder?: string }) {
  const id = useId()
  const path = fieldPath(props.entity, props.field)
  const immediate = props.type === 'color'
  const { registration } = useAutosave(path, props.toCommand as (v: never) => DraftCommand, { delay: immediate ? 250 : 700 })
  return (
    <FieldShell {...props} inputId={id}>
      {(invalid, describedBy) => (
        <input
          id={id}
          type={props.type ?? 'text'}
          placeholder={props.placeholder}
          aria-invalid={invalid}
          aria-describedby={describedBy}
          autoComplete="off"
          {...registration}
        />
      )}
    </FieldShell>
  )
}

export function NumberField(props: FieldProps<number> & { min?: number; step?: number }) {
  const id = useId()
  const path = fieldPath(props.entity, props.field)
  const { registration } = useAutosave(path, props.toCommand as (v: never) => DraftCommand, { delay: 700, valueAsNumber: true })
  return (
    <FieldShell {...props} inputId={id} shapeHint="Enter a whole number.">
      {(invalid, describedBy) => (
        <input
          id={id}
          type="number"
          inputMode="numeric"
          min={props.min ?? 0}
          step={props.step ?? 1}
          aria-invalid={invalid}
          aria-describedby={describedBy}
          {...registration}
        />
      )}
    </FieldShell>
  )
}

export function SelectField(
  props: FieldProps<string> & { options: { value: string; label: string }[]; emptyLabel?: string },
) {
  const id = useId()
  const path = fieldPath(props.entity, props.field)
  const { registration } = useAutosave(path, props.toCommand as (v: never) => DraftCommand, { delay: 0 })
  // A select cannot show null, so "" stands in for it; commands turn "" back into null.
  const value = useWatch({ control: useDesigner().form.control, name: path as Path<ScheduleForm> })
  return (
    <FieldShell {...props} inputId={id}>
      {(invalid, describedBy) => (
        <select id={id} aria-invalid={invalid} aria-describedby={describedBy} {...registration} value={(value as string | null) ?? ''}>
          {props.emptyLabel !== undefined && <option value="">{props.emptyLabel}</option>}
          {props.options.map((option) => (
            <option key={option.value} value={option.value}>
              {option.label}
            </option>
          ))}
        </select>
      )}
    </FieldShell>
  )
}

/** Toggle chips for a list of ids (a session's speakers). Each toggle is saved straight away. */
export function ChipsField(props: FieldProps<string[]> & { options: { value: string; label: string }[]; empty: string }) {
  const { form, send } = useDesigner()
  const id = useId()
  const path = fieldPath(props.entity, props.field) as Path<ScheduleForm>
  const selected = (useWatch({ control: form.control, name: path }) as unknown as string[] | undefined) ?? []

  const toggle = (value: string) => {
    const next = selected.includes(value) ? selected.filter((v) => v !== value) : [...selected, value]
    form.setValue(path, next as never, { shouldDirty: true })
    void send([props.toCommand(next)])
  }

  return (
    <FieldShell {...props} inputId={id}>
      {(invalid, describedBy) => (
        <div id={id} role="group" aria-label={props.label} aria-describedby={describedBy} className={`chips ${invalid ? 'invalid' : ''}`}>
          {props.options.length === 0 && <span className="muted">{props.empty}</span>}
          {props.options.map((option) => (
            <button
              key={option.value}
              type="button"
              className="chip"
              aria-pressed={selected.includes(option.value)}
              onClick={() => toggle(option.value)}
            >
              {option.label}
            </button>
          ))}
        </div>
      )}
    </FieldShell>
  )
}

const SOURCE_LABEL: Record<ChangeSource, string> = { agent: 'Agent', other: 'Another window', you: 'You' }

/** A card for one entity. Glows briefly and names the source when someone else changes it. */
export function EntityCard(props: {
  entity: EntityRef
  className?: string
  accent?: string
  onRemove?: () => void
  removeLabel?: string
  children: ReactNode
}) {
  const highlight = useHighlight(props.entity)
  const entityProblems = useProblems(props.entity, null)
  return (
    <div
      id={`entity-${entityKey(props.entity)}`}
      className={`card ${props.className ?? ''} ${highlight ? `touched touched-${highlight.source}` : ''}`}
      style={props.accent ? { borderLeftColor: props.accent } : undefined}
    >
      {highlight && <span className="touched-badge">{SOURCE_LABEL[highlight.source]} changed this</span>}
      {props.children}
      {entityProblems.length > 0 && (
        <ul className="field-messages card-messages">
          {entityProblems.map((problem) => (
            <li key={problem.code}>{problem.message}</li>
          ))}
        </ul>
      )}
      {props.onRemove && (
        <button type="button" className="remove" onClick={props.onRemove} aria-label={props.removeLabel ?? 'Remove'} title={props.removeLabel ?? 'Remove'}>
          ×
        </button>
      )}
    </div>
  )
}

export { SOURCE_LABEL }
