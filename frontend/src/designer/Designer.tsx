import { useState } from 'react'
import type { ReactNode } from 'react'
import { Controller } from 'react-hook-form'
import type { Path } from 'react-hook-form'
import { ApiError, api } from '../api/client'
import type { Draft, Problem, SessionKind } from '../api/generated/schemas.zod'
import { getPath } from './form'
import type { Group, ScheduleForm } from './form'
import { Timetable } from './Timetable'
import { ChipGroup, Select, TextInput } from './ui'
import { useDraftForm } from './useDraftForm'
import { SOURCE_LABEL, useDraftSession } from './useDraftSession'
import type { ActivityItem, ChangeSource } from './useDraftSession'

const KINDS: { value: SessionKind; label: string }[] = [
  { value: 'talk', label: 'Talk' },
  { value: 'keynote', label: 'Keynote' },
  { value: 'workshop', label: 'Workshop' },
  { value: 'break', label: 'Break' },
]

const TRACK_COLORS = ['#2563eb', '#db2777', '#059669', '#d97706', '#7c3aed', '#0891b2']

const newId = (prefix: string) => `${prefix}_${crypto.randomUUID().slice(0, 8)}`

/** What a newly added entity starts as. */
const blank = {
  room: () => ({ id: newId('room'), name: '', capacity: 0 }),
  track: (existing: number) => ({ id: newId('trk'), name: '', color: TRACK_COLORS[existing % TRACK_COLORS.length] }),
  speaker: () => ({ id: newId('spk'), name: '', company: null }),
  session: (): ScheduleForm['sessions'][string] => ({
    id: newId('ses'),
    title: '',
    kind: 'talk',
    trackId: null,
    roomId: null,
    start: null,
    durationMinutes: 45,
    expectedAttendance: 0,
    speakerIds: [],
  }),
}

function focusEntity(id: string) {
  const element = document.getElementById(`entity-${id}`)
  if (!element) return
  element.scrollIntoView({ behavior: 'smooth', block: 'center' })
  element.querySelector<HTMLElement>('input, select')?.focus({ preventScroll: true })
}

export function Designer(props: { draftId: string; onClose: () => void }) {
  const session = useDraftSession(props.draftId)

  if (session.ended) {
    return (
      <main className="page narrow">
        <div className="notice">
          <h1>{session.ended.kind === 'published' ? 'This draft was published' : 'This draft was discarded'}</h1>
          <p>
            {session.ended.kind === 'published'
              ? 'Its schedule is now the live conference, and the draft is gone.'
              : 'Its unpublished changes are gone.'}
          </p>
          <button type="button" className="primary" onClick={props.onClose}>
            Back to conferences
          </button>
        </div>
      </main>
    )
  }

  if (!session.draft) {
    return (
      <main className="page narrow">
        <p className="muted">Opening draft…</p>
      </main>
    )
  }

  return <DesignerForm draft={session.draft} session={session} onClose={props.onClose} />
}

function DesignerForm(props: { draft: Draft; session: ReturnType<typeof useDraftSession>; onClose: () => void }) {
  const { draft, session } = props
  const { schedule, problems } = draft

  // From here down this is an ordinary form: register inputs, read their errors.
  const { form, save } = useDraftForm(draft, session.patch)
  const { errors } = form.formState
  const field = (path: Path<ScheduleForm>, options?: { valueAsNumber: true }) => ({
    ...form.register(path, options),
    error: (getPath(errors, path) as { message?: string } | undefined)?.message,
  })
  const numberField = (path: Path<ScheduleForm>) => field(path, { valueAsNumber: true })

  // Adding and removing are not field edits, so they go to the backend directly.
  const add = async <G extends Group>(group: G, entity: ScheduleForm[G][string]) => {
    await session.patch({ [group]: { [entity.id]: entity } })
    requestAnimationFrame(() => focusEntity(entity.id))
  }
  const remove = (group: Group, id: string) => session.patch({ [group]: { [id]: null } })

  const card = (type: Problem['entityType'], id: string | null) => ({
    id: `entity-${id ?? 'event'}`,
    highlight: session.highlights[id ?? 'event'],
    messages: problems.filter((p) => p.entityType === type && p.entityId === id && !p.field).map((p) => p.message),
  })
  const listMessages = (list: string) =>
    problems.filter((p) => p.entityType === 'event' && p.field === list).map((p) => p.message)

  const [busy, setBusy] = useState<'publish' | 'discard' | null>(null)
  const [actionError, setActionError] = useState<string | null>(null)

  const publish = async () => {
    setBusy('publish')
    setActionError(null)
    try {
      await api.publishDraft(draft.id)
      props.onClose()
    } catch (error) {
      setActionError(
        error instanceof ApiError && error.problems
          ? `The backend refused to publish: ${error.problems.length} problem(s) remain.`
          : 'Publishing failed. Try again.',
      )
      setBusy(null)
    }
  }

  const discard = async () => {
    if (!window.confirm('Discard this draft? Its unpublished changes will be lost.')) return
    setBusy('discard')
    try {
      await api.discardDraft(draft.id)
      props.onClose()
    } catch {
      setActionError('Discarding failed. Try again.')
      setBusy(null)
    }
  }

  return (
    <>
      <header className="topbar">
        <button type="button" className="link" onClick={props.onClose}>
          ← Conferences
        </button>
        <div className="topbar-title">
          <strong>{schedule.name || 'Untitled conference'}</strong>
          <span className="muted">
            {draft.conferenceId ? 'Draft of a published conference' : 'New conference draft'} · revision {draft.revision}
            {' · '}
            {session.pending > 0 ? 'Saving…' : session.connection === 'live' ? 'Saved' : 'Reconnecting…'}
          </span>
        </div>
        <div className="topbar-actions">
          <span className={problems.length ? 'status bad' : 'status good'}>
            {problems.length ? `${problems.length} problem${problems.length === 1 ? '' : 's'} to fix` : 'Ready to publish'}
          </span>
          <button type="button" onClick={discard} disabled={busy !== null}>
            Discard draft
          </button>
          <button type="button" className="primary" onClick={publish} disabled={busy !== null || problems.length > 0}>
            {busy === 'publish' ? 'Publishing…' : 'Publish'}
          </button>
        </div>
      </header>

      {(actionError ?? session.error) && <p className="banner" role="alert">{actionError ?? session.error}</p>}

      <div className="workspace">
        {/* Leaving a field saves at once; otherwise edits are saved after a short pause. */}
        <form className="canvas" onSubmit={(event) => event.preventDefault()} onBlur={() => void save()} noValidate>
          <section>
            <SectionHead title="Event" />
            <EntityCard {...card('event', null)} className="row">
              <TextInput label="Name" className="grow" {...field('event.name')} />
              <TextInput label="Day starts" type="time" {...field('event.dayStart')} />
              <TextInput label="Day ends" type="time" {...field('event.dayEnd')} />
            </EntityCard>
          </section>

          <div className="resources">
            <section>
              <SectionHead title="Rooms" messages={listMessages('rooms')} addLabel="Add room" onAdd={() => add('rooms', blank.room())} />
              {schedule.rooms.map(({ id }) => (
                <EntityCard key={id} {...card('room', id)} className="row" removeLabel="Remove room" onRemove={() => remove('rooms', id)}>
                  <TextInput label="Name" className="grow" {...field(`rooms.${id}.name`)} />
                  <TextInput label="Seats" className="narrow" type="number" min={0} {...numberField(`rooms.${id}.capacity`)} />
                </EntityCard>
              ))}
            </section>

            <section>
              <SectionHead title="Tracks" addLabel="Add track" onAdd={() => add('tracks', blank.track(schedule.tracks.length))} />
              {schedule.tracks.map(({ id }) => (
                <EntityCard key={id} {...card('track', id)} className="row" removeLabel="Remove track" onRemove={() => remove('tracks', id)}>
                  <TextInput label="Colour" className="swatch" type="color" {...field(`tracks.${id}.color`)} />
                  <TextInput label="Name" className="grow" {...field(`tracks.${id}.name`)} />
                </EntityCard>
              ))}
            </section>

            <section>
              <SectionHead title="Speakers" addLabel="Add speaker" onAdd={() => add('speakers', blank.speaker())} />
              {schedule.speakers.map(({ id }) => (
                <EntityCard key={id} {...card('speaker', id)} className="row" removeLabel="Remove speaker" onRemove={() => remove('speakers', id)}>
                  <TextInput label="Name" className="grow" {...field(`speakers.${id}.name`)} />
                  <TextInput label="Company" className="grow" {...field(`speakers.${id}.company`)} />
                </EntityCard>
              ))}
            </section>
          </div>

          <section>
            <SectionHead title="The day" />
            <Timetable schedule={schedule} problems={problems} highlights={session.highlights} onSelect={focusEntity} />
          </section>

          <section>
            <SectionHead title="Sessions" messages={listMessages('sessions')} addLabel="Add session" onAdd={() => add('sessions', blank.session())} />
            {schedule.sessions.map(({ id, trackId }) => (
              <EntityCard
                key={id}
                {...card('session', id)}
                className="session"
                accent={schedule.tracks.find((t) => t.id === trackId)?.color}
                removeLabel="Remove session"
                onRemove={() => remove('sessions', id)}
              >
                <TextInput label="Title" className="span-3" placeholder="Session title" {...field(`sessions.${id}.title`)} />
                <Select
                  label="Track"
                  className="span-2"
                  placeholder="No track"
                  options={schedule.tracks.map((t) => ({ value: t.id, label: t.name || 'Unnamed track' }))}
                  {...field(`sessions.${id}.trackId`)}
                />
                <Select label="Kind" className="span-1" options={KINDS} {...field(`sessions.${id}.kind`)} />
                <Select
                  label="Room"
                  className="span-2"
                  placeholder="No room"
                  options={schedule.rooms.map((r) => ({ value: r.id, label: `${r.name || 'Unnamed room'} (${r.capacity})` }))}
                  {...field(`sessions.${id}.roomId`)}
                />
                <TextInput label="Starts" className="span-2" type="time" {...field(`sessions.${id}.start`)} />
                <TextInput label="Minutes" className="span-1" type="number" min={0} step={5} {...numberField(`sessions.${id}.durationMinutes`)} />
                <TextInput label="Expected" className="span-1" type="number" min={0} {...numberField(`sessions.${id}.expectedAttendance`)} />
                <Controller
                  control={form.control}
                  name={`sessions.${id}.speakerIds`}
                  render={({ field: speakers, fieldState }) => (
                    <ChipGroup
                      label="Speakers"
                      className="span-6"
                      empty="Add speakers above first."
                      options={schedule.speakers.map((s) => ({ value: s.id, label: s.name || 'Unnamed speaker' }))}
                      value={speakers.value ?? []}
                      onChange={speakers.onChange}
                      error={fieldState.error?.message}
                    />
                  )}
                />
              </EntityCard>
            ))}
            {schedule.sessions.length === 0 && <p className="muted">No sessions yet.</p>}
          </section>
        </form>

        <aside className="side">
          <ProblemsPanel problems={problems} draft={draft} />
          <ActivityPanel activity={session.activity} />
        </aside>
      </div>
    </>
  )
}

function SectionHead(props: { title: string; messages?: string[]; onAdd?: () => void; addLabel?: string }) {
  return (
    <div className="section-head">
      <h2>{props.title}</h2>
      {props.onAdd && (
        <button type="button" onClick={props.onAdd}>
          + {props.addLabel}
        </button>
      )}
      {props.messages && props.messages.length > 0 && (
        <ul className="field-messages">
          {props.messages.map((message) => (
            <li key={message}>{message}</li>
          ))}
        </ul>
      )}
    </div>
  )
}

/** A card for one entity. Glows briefly and names the source when someone else changes it. */
function EntityCard(props: {
  id: string
  highlight?: { source: ChangeSource }
  /** Problems about the entity as a whole rather than one of its fields. */
  messages: string[]
  className?: string
  accent?: string
  onRemove?: () => void
  removeLabel?: string
  children: ReactNode
}) {
  const { highlight } = props
  return (
    <div
      id={props.id}
      className={`card ${props.className ?? ''} ${highlight ? `touched touched-${highlight.source}` : ''}`}
      style={props.accent ? { borderLeftColor: props.accent } : undefined}
    >
      {highlight && <span className="touched-badge">{SOURCE_LABEL[highlight.source]} changed this</span>}
      {props.children}
      {props.messages.length > 0 && (
        <ul className="field-messages card-messages">
          {props.messages.map((message) => (
            <li key={message}>{message}</li>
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

function ProblemsPanel(props: { problems: Problem[]; draft: Draft }) {
  const { schedule } = props.draft
  const nameOf = (problem: Problem) => {
    switch (problem.entityType) {
      case 'room':
        return schedule.rooms.find((r) => r.id === problem.entityId)?.name || 'Unnamed room'
      case 'track':
        return schedule.tracks.find((t) => t.id === problem.entityId)?.name || 'Unnamed track'
      case 'speaker':
        return schedule.speakers.find((s) => s.id === problem.entityId)?.name || 'Unnamed speaker'
      case 'session':
        return schedule.sessions.find((s) => s.id === problem.entityId)?.title || 'Untitled session'
      default:
        return 'Event'
    }
  }
  return (
    <section className="panel">
      <h2>Problems</h2>
      {props.problems.length === 0 ? (
        <p className="muted">None. The backend's rules are all satisfied, so this draft can be published.</p>
      ) : (
        <ul className="problem-list">
          {props.problems.map((problem, index) => (
            <li key={index}>
              <button type="button" onClick={() => focusEntity(problem.entityId ?? 'event')}>
                <strong>{nameOf(problem)}</strong>
                <span>{problem.message}</span>
              </button>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}

function ActivityPanel(props: { activity: ActivityItem[] }) {
  return (
    <section className="panel">
      <h2>Activity</h2>
      {props.activity.length === 0 ? (
        <p className="muted">Changes appear here as they happen, whether you make them or an agent does through the MCP server.</p>
      ) : (
        <ul className="activity">
          {props.activity.map((item) => (
            <li key={item.revision} className={`from-${item.source}`}>
              <span className="who">{SOURCE_LABEL[item.source]}</span>
              <span>{item.summary}</span>
              <time dateTime={item.at}>{new Date(item.at).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit' })}</time>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
