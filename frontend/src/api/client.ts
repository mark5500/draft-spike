import * as z from 'zod'
import {
  ConferenceSummary,
  Draft,
  DraftSummary,
  HttpValidationProblemDetails,
  Problem,
  PublishResult,
} from './generated/schemas.zod'
import type { SchedulePatch } from '../designer/form'

/** Identifies this browser tab, so it can tell its own changes from everyone else's. */
export const clientId = crypto.randomUUID()

export class ApiError extends Error {
  status: number
  /** Field errors from a 400, keyed by form path, like "rooms.room_ab12.capacity". */
  errors?: Record<string, string[]>
  /** Outstanding business-rule problems from a refused publish. */
  problems?: Problem[]

  constructor(status: number, message: string) {
    super(message)
    this.status = status
  }
}

const PublishRefused = z.object({ detail: z.string().nullish(), problems: z.array(Problem).optional() })

async function request<T>(schema: z.ZodType<T>, url: string, init?: RequestInit): Promise<T> {
  const response = await fetch(url, {
    ...init,
    headers: { 'Content-Type': 'application/json', 'X-Client-Id': clientId, ...init?.headers },
  })

  if (!response.ok) {
    const body: unknown = await response.json().catch(() => null)
    const error = new ApiError(response.status, `Request failed (${response.status})`)
    const validation = HttpValidationProblemDetails.safeParse(body)
    if (validation.success) {
      error.errors = validation.data.errors
      error.message = validation.data.detail ?? validation.data.title ?? error.message
    }
    const refused = PublishRefused.safeParse(body)
    if (refused.success) error.problems = refused.data.problems
    throw error
  }

  if (response.status === 204) return undefined as T
  // Responses are checked against the schemas generated from the backend's OpenAPI document.
  return schema.parse(await response.json())
}

const post = (body?: unknown): RequestInit => ({ method: 'POST', body: body === undefined ? undefined : JSON.stringify(body) })

export const api = {
  listConferences: () => request(z.array(ConferenceSummary), '/api/conferences'),
  listDrafts: () => request(z.array(DraftSummary), '/api/drafts'),
  createDraft: (name: string | null) => request(Draft, '/api/drafts', post({ name })),
  openConferenceDraft: (conferenceId: string) => request(Draft, `/api/conferences/${conferenceId}/draft`, post()),
  patchDraft: (draftId: string, patch: SchedulePatch) =>
    request(Draft, `/api/drafts/${draftId}`, { method: 'PATCH', body: JSON.stringify(patch) }),
  publishDraft: (draftId: string) => request(PublishResult, `/api/drafts/${draftId}/publish`, post()),
  discardDraft: (draftId: string) => request(z.void(), `/api/drafts/${draftId}`, { method: 'DELETE' }),
}
