import { useEffect, useState } from 'react'
import { ConferenceList } from './ConferenceList'
import { Designer } from './designer/Designer'

// The open draft lives in the URL hash (#/drafts/<id>) so a reload returns to it.
const draftIdFromHash = () => window.location.hash.match(/^#\/drafts\/(.+)$/)?.[1] ?? null

export default function App() {
  const [draftId, setDraftId] = useState(draftIdFromHash)

  useEffect(() => {
    const onChange = () => setDraftId(draftIdFromHash())
    window.addEventListener('hashchange', onChange)
    return () => window.removeEventListener('hashchange', onChange)
  }, [])

  const go = (id: string | null) => {
    window.location.hash = id ? `#/drafts/${id}` : '#/'
  }

  return draftId ? (
    <Designer key={draftId} draftId={draftId} onClose={() => go(null)} />
  ) : (
    <ConferenceList onOpenDraft={go} />
  )
}
