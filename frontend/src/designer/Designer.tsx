import { useEffect, useMemo, useRef, useState } from 'react'
import { zodResolver } from '@hookform/resolvers/zod'
import { useForm } from 'react-hook-form'
import type { Path } from 'react-hook-form'
import { ApiError, api } from '../api/client'
import type { Draft, DraftCommand, Problem, SessionKind } from '../api/generated/schemas.zod'
import { cmd } from './commands'
import { ChipsField, DesignerContext, EntityCard, NumberField, SOURCE_LABEL, SelectField, TextField, useProblems } from './fields'
import type { DesignerContextValue } from './fields'
import { ScheduleForm, getPath, leafPaths, sameValue, toForm } from './form'
import { Timetable } from './Timetable'
import { useDraftSession } from './useDraftSession'
import type { ActivityItem } from './useDraftSession'

const KINDS: { value: SessionKind; label: string }[] = [
  { value: 'talk', label: 'Talk' },
  { value: 'keynote', label: 'Keynote' },
  { value: 'workshop', label: 'Workshop' },
  { value: 'break', label: 'Break' },
]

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
  const server = useMemo(() => toForm(draft.schedule), [draft.schedule])

  const form = useForm<ScheduleForm>({
    resolver: zodResolver(ScheduleForm),
    defaultValues: server,
    mode: 'onChange',
  })

  // Keep the form in step with the backend. For each field: if the form still holds what the
  // backend last said, take the new value; if the user has an unsaved edit there, leave it alone
  // (it is sent when they pause, and the last write wins).
  // React Hook Form's own `values` + `keepDirtyValues` is not used because a field stayed
  // "dirty" after it was saved and then ignored later changes made elsewhere.
  const previous = useRef(server)
  useEffect(() => {
    const before = previous.current
    previous.current = server
    if (before === server) return

    for (const path of leafPaths(server)) {
      const next = getPath(server, path)
      const mine = form.getValues(path as Path<ScheduleForm>)
      if (sameValue(mine, next)) continue
      if (mine === undefined || sameValue(mine, getPath(before, path))) {
        form.setValue(path as Path<ScheduleForm>, next as never)
        form.clearErrors(path as Path<ScheduleForm>)
      }
    }
    for (const group of ['rooms', 'tracks', 'speakers', 'sessions'] as const) {
      for (const id of Object.keys(before[group])) {
        if (!(id in server[group])) form.unregister(`${group}.${id}`)
      }
    }
  }, [server, form])

  const context: DesignerContextValue = {
    form,
    server,
    problems: draft.problems,
    highlights: session.highlights,
    send: session.send,
  }

  const [busy, setBusy] = useState<'publish' | 'discard' | null>(null)
  const [actionError, setActionError] = useState<string | null>(null)

  const add = async (command: DraftCommand) => {
    const result = await session.send([command])
    const id = result.draft?.lastChange?.entityIds[0]
    if (id) requestAnimationFrame(() => focusEntity(id))
  }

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

  const { schedule, problems } = draft
  const roomOptions = schedule.rooms.map((r) => ({ value: r.id, label: `${r.name || 'Unnamed room'} (${r.capacity})` }))
  const trackOptions = schedule.tracks.map((t) => ({ value: t.id, label: t.name || 'Unnamed track' }))
  const speakerOptions = schedule.speakers.map((s) => ({ value: s.id, label: s.name || 'Unnamed speaker' }))

  return (
    <DesignerContext.Provider value={context}>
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
        <form className="canvas" onSubmit={(event) => event.preventDefault()} noValidate>
          <EventSection />

          <div className="resources">
            <section>
              <SectionHead title="Rooms" field="rooms" onAdd={() => add(cmd.addRoom())} addLabel="Add room" />
              {schedule.rooms.map((room) => (
                <EntityCard key={room.id} entity={{ type: 'room', id: room.id }} className="row" removeLabel="Remove room" onRemove={() => session.send([cmd.removeRoom(room.id)])}>
                  <TextField entity={{ type: 'room', id: room.id }} field="name" label="Name" className="grow" toCommand={(name) => cmd.updateRoom(room.id, { name })} />
                  <NumberField entity={{ type: 'room', id: room.id }} field="capacity" label="Seats" className="narrow" toCommand={(capacity) => cmd.updateRoom(room.id, { capacity })} />
                </EntityCard>
              ))}
            </section>

            <section>
              <SectionHead title="Tracks" onAdd={() => add(cmd.addTrack(schedule.tracks.length))} addLabel="Add track" />
              {schedule.tracks.map((track) => (
                <EntityCard key={track.id} entity={{ type: 'track', id: track.id }} className="row" removeLabel="Remove track" onRemove={() => session.send([cmd.removeTrack(track.id)])}>
                  <TextField entity={{ type: 'track', id: track.id }} field="color" label="Colour" type="color" className="swatch" toCommand={(color) => cmd.updateTrack(track.id, { color })} />
                  <TextField entity={{ type: 'track', id: track.id }} field="name" label="Name" className="grow" toCommand={(name) => cmd.updateTrack(track.id, { name })} />
                </EntityCard>
              ))}
            </section>

            <section>
              <SectionHead title="Speakers" onAdd={() => add(cmd.addSpeaker())} addLabel="Add speaker" />
              {schedule.speakers.map((speaker) => (
                <EntityCard key={speaker.id} entity={{ type: 'speaker', id: speaker.id }} className="row" removeLabel="Remove speaker" onRemove={() => session.send([cmd.removeSpeaker(speaker.id)])}>
                  <TextField entity={{ type: 'speaker', id: speaker.id }} field="name" label="Name" className="grow" toCommand={(name) => cmd.updateSpeaker(speaker.id, { name })} />
                  <TextField entity={{ type: 'speaker', id: speaker.id }} field="company" label="Company" className="grow" toCommand={(company) => cmd.updateSpeaker(speaker.id, { company })} />
                </EntityCard>
              ))}
            </section>
          </div>

          <section>
            <SectionHead title="The day" />
            <Timetable schedule={schedule} problems={problems} highlights={session.highlights} onSelect={focusEntity} />
          </section>

          <section>
            <SectionHead title="Sessions" field="sessions" onAdd={() => add(cmd.addSession())} addLabel="Add session" />
            {schedule.sessions.map((s) => {
              const entity = { type: 'session', id: s.id } as const
              const scheduleWith = (roomId: string | null, start: string | null) => cmd.scheduleSession(s.id, roomId, start)
              return (
                <EntityCard
                  key={s.id}
                  entity={entity}
                  className="session"
                  accent={schedule.tracks.find((t) => t.id === s.trackId)?.color}
                  removeLabel="Remove session"
                  onRemove={() => session.send([cmd.removeSession(s.id)])}
                >
                  <TextField entity={entity} field="title" label="Title" className="span-3" placeholder="Session title" toCommand={(title) => cmd.updateSession(s.id, { title })} />
                  <SelectField entity={entity} field="trackId" label="Track" className="span-2" options={trackOptions} emptyLabel="No track" toCommand={(trackId) => cmd.setSessionTrack(s.id, trackId)} />
                  <SelectField entity={entity} field="kind" label="Kind" className="span-1" options={KINDS} toCommand={(kind) => cmd.updateSession(s.id, { kind: kind as SessionKind })} />
                  <SelectField entity={entity} field="roomId" label="Room" className="span-2" options={roomOptions} emptyLabel="No room" toCommand={(roomId) => scheduleWith(roomId, form.getValues(`sessions.${s.id}.start`))} />
                  <TextField entity={entity} field="start" label="Starts" type="time" className="span-2" toCommand={(start) => scheduleWith(form.getValues(`sessions.${s.id}.roomId`), start)} />
                  <NumberField entity={entity} field="durationMinutes" label="Minutes" className="span-1" step={5} toCommand={(durationMinutes) => cmd.updateSession(s.id, { durationMinutes })} />
                  <NumberField entity={entity} field="expectedAttendance" label="Expected" className="span-1" toCommand={(expectedAttendance) => cmd.updateSession(s.id, { expectedAttendance })} />
                  <ChipsField entity={entity} field="speakerIds" label="Speakers" className="span-6" options={speakerOptions} empty="Add speakers above first." toCommand={(speakerIds) => cmd.setSessionSpeakers(s.id, speakerIds)} />
                </EntityCard>
              )
            })}
            {schedule.sessions.length === 0 && <p className="muted">No sessions yet.</p>}
          </section>
        </form>

        <aside className="side">
          <ProblemsPanel problems={problems} draft={draft} />
          <ActivityPanel activity={session.activity} />
        </aside>
      </div>
    </DesignerContext.Provider>
  )
}

function SectionHead(props: { title: string; field?: string; onAdd?: () => void; addLabel?: string }) {
  // Problems about a whole list ("Add at least one room") are reported against the event.
  const listProblems = useProblems({ type: 'event' }, props.field ?? '__none__')
  return (
    <div className="section-head">
      <h2>{props.title}</h2>
      {props.onAdd && (
        <button type="button" onClick={props.onAdd}>
          + {props.addLabel}
        </button>
      )}
      {listProblems.length > 0 && (
        <ul className="field-messages">
          {listProblems.map((problem) => (
            <li key={problem.code}>{problem.message}</li>
          ))}
        </ul>
      )}
    </div>
  )
}

function EventSection() {
  const entity = { type: 'event' } as const
  return (
    <section>
      <SectionHead title="Event" />
      <EntityCard entity={entity} className="row">
        <TextField entity={entity} field="name" label="Name" className="grow" toCommand={(name) => cmd.updateEvent({ name })} />
        <TextField entity={entity} field="dayStart" label="Day starts" type="time" toCommand={(dayStart) => cmd.updateEvent({ dayStart })} />
        <TextField entity={entity} field="dayEnd" label="Day ends" type="time" toCommand={(dayEnd) => cmd.updateEvent({ dayEnd })} />
      </EntityCard>
    </section>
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
