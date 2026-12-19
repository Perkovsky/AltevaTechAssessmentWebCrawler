import { requestJson, requestVoid } from './client'
import {
  capabilitiesSchema,
  jobListSchema,
  jobSchema,
  jobTreeSchema,
  pageLinksSchema,
  startCrawlResponseSchema,
  type Capabilities,
  type Job,
  type JobList,
  type JobTree,
  type PageLinks,
  type RenderMode,
  type StartCrawlResponse,
} from './schemas'

export interface StartCrawlRequest {
  url: string
  maxDepth?: number
  maxPages?: number
  /** Server default is "Auto" when omitted. */
  renderMode?: RenderMode
}

const enc = encodeURIComponent

export function startCrawl(request: StartCrawlRequest): Promise<StartCrawlResponse> {
  return requestJson('/api/jobs', startCrawlResponseSchema, { method: 'POST', body: request })
}

export function getCapabilities(signal?: AbortSignal): Promise<Capabilities> {
  return requestJson('/api/capabilities', capabilitiesSchema, { signal })
}

export function getJob(jobId: string, signal?: AbortSignal): Promise<Job> {
  return requestJson(`/api/jobs/${enc(jobId)}`, jobSchema, { signal })
}

export function getJobTree(jobId: string, signal?: AbortSignal): Promise<JobTree> {
  return requestJson(`/api/jobs/${enc(jobId)}/tree`, jobTreeSchema, { signal })
}

export function getPageLinks(
  jobId: string,
  pageId: number,
  signal?: AbortSignal,
): Promise<PageLinks> {
  return requestJson(`/api/jobs/${enc(jobId)}/pages/${pageId}/links`, pageLinksSchema, { signal })
}

export interface ListJobsParams {
  limit: number
  cursor?: string | undefined
}

export function listJobs(
  { limit, cursor }: ListJobsParams,
  signal?: AbortSignal,
): Promise<JobList> {
  const query = new URLSearchParams({ limit: String(limit) })
  if (cursor) query.set('cursor', cursor)
  return requestJson(`/api/jobs?${query.toString()}`, jobListSchema, { signal })
}

export function cancelJob(jobId: string): Promise<void> {
  return requestVoid(`/api/jobs/${enc(jobId)}/cancel`, { method: 'POST' })
}
