import type { ComponentProps, ReactNode } from 'react'

// Stand-ins for a component library. Nothing here knows about drafts or React Hook Form: each
// takes a label, an optional error message, and otherwise behaves like the native element.

type Labelled = { label: string; error?: string; className?: string }

function Shell(props: Labelled & { group?: boolean; children: ReactNode }) {
  const className = `field ${props.error ? 'invalid' : ''} ${props.className ?? ''}`
  const body = (
    <>
      <span className="field-label">{props.label}</span>
      {props.children}
      {props.error && <span className="field-messages">{props.error}</span>}
    </>
  )
  return props.group ? (
    <div className={className} role="group" aria-label={props.label}>
      {body}
    </div>
  ) : (
    <label className={className}>{body}</label>
  )
}

export function TextInput({ label, error, className, ...input }: Labelled & ComponentProps<'input'>) {
  return (
    <Shell label={label} error={error} className={className}>
      <input autoComplete="off" aria-invalid={Boolean(error)} {...input} />
    </Shell>
  )
}

export function Select({
  label,
  error,
  className,
  options,
  placeholder,
  ...select
}: Labelled & ComponentProps<'select'> & { options: { value: string; label: string }[]; placeholder?: string }) {
  return (
    <Shell label={label} error={error} className={className}>
      <select aria-invalid={Boolean(error)} {...select}>
        {placeholder !== undefined && <option value="">{placeholder}</option>}
        {options.map((option) => (
          <option key={option.value} value={option.value}>
            {option.label}
          </option>
        ))}
      </select>
    </Shell>
  )
}

/** Toggle chips for a list of values: value in, onChange out. */
export function ChipGroup(
  props: Labelled & {
    value: string[]
    onChange: (value: string[]) => void
    options: { value: string; label: string }[]
    empty: string
  },
) {
  const toggle = (value: string) =>
    props.onChange(props.value.includes(value) ? props.value.filter((v) => v !== value) : [...props.value, value])
  return (
    <Shell label={props.label} error={props.error} className={props.className} group>
      <div className="chips">
        {props.options.length === 0 && <span className="muted">{props.empty}</span>}
        {props.options.map((option) => (
          <button key={option.value} type="button" className="chip" aria-pressed={props.value.includes(option.value)} onClick={() => toggle(option.value)}>
            {option.label}
          </button>
        ))}
      </div>
    </Shell>
  )
}
