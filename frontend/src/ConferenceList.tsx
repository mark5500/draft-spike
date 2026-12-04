import { useEffect, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from './api/client'

export function ConferenceList(props: { onOpenDraft: (draftId: string) => void }) {
  const queryClient = useQueryClient()
  const conferences = useQuery({ queryKey: ['conferences'], queryFn: api.listConferences })
  const drafts = useQuery({ queryKey: ['drafts'], queryFn: api.listDrafts })
  const [error, setError] = useState<string | null>(null)

  // The backend says when either list changes (including when the agent creates or publishes a draft).
  useEffect(() => {
    const source = new EventSource('/api/events')
    source.onmessage = () => void queryClient.invalidateQueries()
    return () => source.close()
  }, [queryClient])

  const open = async (start: () => Promise<{ id: string }>) => {
    setError(null)
    try {
      props.onOpenDraft((await start()).id)
    } catch {
      setError('Could not open a draft. Is the backend running?')
    }
  }

  const newDrafts = drafts.data?.filter((draft) => !draft.conferenceId) ?? []

  return (
    <main className="page narrow">
      <header className="list-head">
        <div>
          <h1>Conferences</h1>
          <p className="muted">Edit a published schedule or start a new one. Either way you work on a draft until you publish.</p>
        </div>
        <button type="button" className="primary" onClick={() => open(() => api.createDraft(null))}>
          New conference
        </button>
      </header>

      {error && <p className="banner" role="alert">{error}</p>}
      {(conferences.isError || drafts.isError) && (
        <p className="banner" role="alert">Could not reach the backend on port 5080. Start it and this page will recover.</p>
      )}

      <h2>Published</h2>
      <ul className="tiles">
        {conferences.data?.map((conference) => (
          <li key={conference.id}>
            <div>
              <strong>{conference.name}</strong>
              <span className="muted">
                {conference.sessionCount} sessions · {conference.roomCount} rooms · version {conference.version}
              </span>
            </div>
            <button type="button" onClick={() => open(() => api.openConferenceDraft(conference.id))}>
              {conference.draftId ? 'Continue draft' : 'Edit'}
            </button>
          </li>
        ))}
        {conferences.data?.length === 0 && <li className="muted">Nothing published yet.</li>}
      </ul>

      <h2>New conference drafts</h2>
      <ul className="tiles">
        {newDrafts.map((draft) => (
          <li key={draft.id}>
            <div>
              <strong>{draft.name || 'Untitled conference'}</strong>
              <span className="muted">
                revision {draft.revision} ·{' '}
                {draft.problemCount ? `${draft.problemCount} problem${draft.problemCount === 1 ? '' : 's'} to fix` : 'ready to publish'}
              </span>
            </div>
            <button type="button" onClick={() => props.onOpenDraft(draft.id)}>
              Continue draft
            </button>
          </li>
        ))}
        {newDrafts.length === 0 && <li className="muted">No drafts of new conferences.</li>}
      </ul>
    </main>
  )
}
