import { useCallback, useEffect, useReducer, useRef } from 'react'
import { ApiError, api, clientId } from '../api/client'
import { DraftEvent } from '../api/generated/schemas.zod'
import type { Draft } from '../api/generated/schemas.zod'
import type { SchedulePatch } from './form'

export type ChangeSource = 'you' | 'agent' | 'other'

export const SOURCE_LABEL: Record<ChangeSource, string> = { agent: 'Agent', other: 'Another window', you: 'You' }

export type ActivityItem = { revision: number; source: ChangeSource; summary: string; at: string }

type State = {
  draft: Draft | null
  /** Set once the draft stops existing, whoever ended it. */
  ended: { kind: 'published' | 'discarded'; conferenceId: string | null } | null
  connection: 'connecting' | 'live' | 'reconnecting'
  activity: ActivityItem[]
  /** Entity id -> who touched it and when the highlight expires. Only for changes made elsewhere. */
  highlights: Record<string, { source: ChangeSource; until: number }>
  pending: number
  error: string | null
}

type Action =
  | { type: 'snapshot'; draft: Draft; now: number }
  | { type: 'ended'; kind: 'published' | 'discarded'; conferenceId: string | null }
  | { type: 'connection'; value: State['connection'] }
  | { type: 'pending'; delta: number }
  | { type: 'error'; message: string | null }
  | { type: 'prune'; now: number }

const HIGHLIGHT_MS = 6000

function sourceOf(draft: Draft): ChangeSource {
  const change = draft.lastChange
  if (change?.origin === 'agent') return 'agent'
  return change?.clientId === clientId ? 'you' : 'other'
}

function reducer(state: State, action: Action): State {
  switch (action.type) {
    case 'snapshot': {
      const { draft } = action
      // The same revision can arrive twice (HTTP response and SSE echo); only move forward.
      if (state.draft && draft.revision <= state.draft.revision) return state
      const change = draft.lastChange
      if (!state.draft || !change) return { ...state, draft }

      const source = sourceOf(draft)
      const highlights = { ...state.highlights }
      if (source !== 'you') {
        for (const id of change.entityIds) highlights[id] = { source, until: action.now + HIGHLIGHT_MS }
      }
      const item: ActivityItem = { revision: draft.revision, source, summary: change.summary, at: change.at }
      return { ...state, draft, highlights, activity: [item, ...state.activity].slice(0, 40) }
    }
    case 'ended':
      return { ...state, ended: { kind: action.kind, conferenceId: action.conferenceId } }
    case 'connection':
      return { ...state, connection: action.value }
    case 'pending':
      return { ...state, pending: state.pending + action.delta }
    case 'error':
      return { ...state, error: action.message }
    case 'prune': {
      const live = Object.entries(state.highlights).filter(([, h]) => h.until > action.now)
      return live.length === Object.keys(state.highlights).length ? state : { ...state, highlights: Object.fromEntries(live) }
    }
  }
}

const initial: State = {
  draft: null,
  ended: null,
  connection: 'connecting',
  activity: [],
  highlights: {},
  pending: 0,
  error: null,
}

/**
 * The saved draft; or, if the backend refused the patch, its messages keyed by form path.
 * Both are null when the request itself failed (the session's `error` says why).
 */
export type PatchResult = { draft: Draft | null; errors: Record<string, string[]> | null }

/**
 * Owns one draft's client-side state: subscribes to the backend's event stream for it and sends
 * patches. Every change - from this tab, another tab or the MCP server - arrives as a snapshot
 * with a revision number, and the newest revision wins.
 */
export function useDraftSession(draftId: string) {
  const [state, dispatch] = useReducer(reducer, initial)
  const queue = useRef<Promise<unknown>>(Promise.resolve())

  useEffect(() => {
    const source = new EventSource(`/api/drafts/${draftId}/events`)
    source.onopen = () => dispatch({ type: 'connection', value: 'live' })
    source.onerror = () => dispatch({ type: 'connection', value: 'reconnecting' })
    source.onmessage = (message) => {
      const event = DraftEvent.parse(JSON.parse(message.data))
      if (event.kind === 'snapshot' && event.draft) {
        dispatch({ type: 'snapshot', draft: event.draft, now: Date.now() })
      } else if (event.kind === 'published' || event.kind === 'discarded') {
        dispatch({ type: 'ended', kind: event.kind, conferenceId: event.conferenceId })
        source.close()
      }
    }
    return () => source.close()
  }, [draftId])

  const hasHighlights = Object.keys(state.highlights).length > 0
  useEffect(() => {
    if (!hasHighlights) return
    const timer = window.setInterval(() => dispatch({ type: 'prune', now: Date.now() }), 1000)
    return () => window.clearInterval(timer)
  }, [hasHighlights])

  /** Sends patches in order. */
  const patch = useCallback(
    (changes: SchedulePatch): Promise<PatchResult> => {
      const run = async (): Promise<PatchResult> => {
        dispatch({ type: 'pending', delta: 1 })
        try {
          const draft = await api.patchDraft(draftId, changes)
          dispatch({ type: 'snapshot', draft, now: Date.now() })
          dispatch({ type: 'error', message: null })
          return { draft, errors: null }
        } catch (error) {
          if (error instanceof ApiError && error.errors) return { draft: null, errors: error.errors }
          const message = error instanceof Error ? error.message : 'Something went wrong'
          dispatch({ type: 'error', message: `Could not save your change: ${message}` })
          return { draft: null, errors: null }
        } finally {
          dispatch({ type: 'pending', delta: -1 })
        }
      }
      const next = queue.current.then(run, run)
      queue.current = next
      return next
    },
    [draftId],
  )

  return { ...state, patch }
}
