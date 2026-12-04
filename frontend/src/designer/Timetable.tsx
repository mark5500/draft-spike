import type { Problem, Schedule, Session } from '../api/generated/schemas.zod'
import type { ChangeSource } from './useDraftSession'

const PX_PER_MINUTE = 1.15
const NO_ROOM = '__none__'

const minutes = (time: string | null) => {
  const match = time?.match(/^(\d{2}):(\d{2})$/)
  return match ? Number(match[1]) * 60 + Number(match[2]) : null
}

const clock = (total: number) =>
  `${String(Math.floor(total / 60)).padStart(2, '0')}:${String(total % 60).padStart(2, '0')}`

type Block = { session: Session; start: number; end: number; indent: boolean }

/** Read-only picture of the day: one column per room, so clashes and agent moves are visible at a glance. */
export function Timetable(props: {
  schedule: Schedule
  problems: Problem[]
  highlights: Record<string, { source: ChangeSource; until: number }>
  onSelect: (sessionId: string) => void
}) {
  const { schedule } = props
  const placed = schedule.sessions.flatMap((session) => {
    const start = minutes(session.start)
    return start === null || session.durationMinutes <= 0 ? [] : [{ session, start, end: start + session.durationMinutes }]
  })
  const unscheduled = schedule.sessions.length - placed.length

  const dayStart = Math.min(minutes(schedule.dayStart) ?? 540, ...placed.map((b) => b.start))
  const dayEnd = Math.max(minutes(schedule.dayEnd) ?? 1020, ...placed.map((b) => b.end))
  const from = Math.floor(dayStart / 60) * 60
  const to = Math.ceil(dayEnd / 60) * 60
  const hours = Array.from({ length: (to - from) / 60 + 1 }, (_, i) => from + i * 60)

  const columns = [
    ...schedule.rooms.map((room) => ({ id: room.id, name: room.name || 'Unnamed room', detail: `${room.capacity} seats` })),
    ...(placed.some((b) => !b.session.roomId) ? [{ id: NO_ROOM, name: 'No room', detail: 'breaks, unassigned' }] : []),
  ]

  const blocksFor = (columnId: string): Block[] => {
    const own = placed
      .filter((b) => (b.session.roomId ?? NO_ROOM) === columnId)
      .sort((a, b) => a.start - b.start)
    // A block that starts while an earlier one in the same room is still running is nudged right.
    return own.map((block, index) => ({
      ...block,
      indent: own.slice(0, index).some((earlier) => earlier.end > block.start),
    }))
  }

  const trackColor = (session: Session) => schedule.tracks.find((t) => t.id === session.trackId)?.color
  const hasProblem = (session: Session) => props.problems.some((p) => p.entityId === session.id)

  if (columns.length === 0) {
    return <p className="muted">Add a room and schedule a session to see the day take shape.</p>
  }

  return (
    <div className="timetable-wrap">
      <div className="timetable" style={{ gridTemplateColumns: `3.25rem repeat(${columns.length}, minmax(9rem, 1fr))` }}>
        <div />
        {columns.map((column) => (
          <div key={column.id} className="timetable-head">
            <strong>{column.name}</strong>
            <span>{column.detail}</span>
          </div>
        ))}

        <div className="timetable-axis" style={{ height: (to - from) * PX_PER_MINUTE }}>
          {hours.map((hour) => (
            <span key={hour} style={{ top: (hour - from) * PX_PER_MINUTE }}>
              {clock(hour)}
            </span>
          ))}
        </div>

        {columns.map((column) => (
          <div key={column.id} className="timetable-column" style={{ height: (to - from) * PX_PER_MINUTE }}>
            {hours.map((hour) => (
              <i key={hour} style={{ top: (hour - from) * PX_PER_MINUTE }} />
            ))}
            {blocksFor(column.id).map(({ session, start, end, indent }) => {
              const highlight = props.highlights[session.id]
              return (
                <button
                  key={session.id}
                  type="button"
                  className={`block kind-${session.kind} ${hasProblem(session) ? 'has-problem' : ''} ${highlight ? `touched touched-${highlight.source}` : ''}`}
                  style={{
                    top: (start - from) * PX_PER_MINUTE,
                    height: Math.max((end - start) * PX_PER_MINUTE - 2, 18),
                    left: indent ? '38%' : 3,
                    borderLeftColor: trackColor(session) ?? 'var(--line-strong)',
                  }}
                  onClick={() => props.onSelect(session.id)}
                  title={`${session.title || 'Untitled session'} · ${clock(start)}–${clock(end)}`}
                >
                  <span className="block-title">{session.title || 'Untitled session'}</span>
                  <span className="block-time">
                    {clock(start)}–{clock(end)}
                  </span>
                </button>
              )
            })}
          </div>
        ))}
      </div>
      {unscheduled > 0 && (
        <p className="muted timetable-note">
          {unscheduled} session{unscheduled === 1 ? '' : 's'} without a start time {unscheduled === 1 ? 'is' : 'are'} not shown.
        </p>
      )}
    </div>
  )
}
