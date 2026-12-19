import { z } from 'zod'

/** ISO-8601 timestamp; validated loosely so that any offset/precision the server emits is accepted. */
const isoDateTime = z
  .string()
  .refine((value) => !Number.isNaN(Date.parse(value)), { error: 'Invalid ISO-8601 timestamp' })

export const JOB_STATUSES = ['Pending', 'Running', 'Completed', 'Failed', 'Canceled'] as const
export const jobStatusSchema = z.enum(JOB_STATUSES)
export type JobStatus = z.infer<typeof jobStatusSchema>

export const TERMINAL_JOB_STATUSES: readonly JobStatus[] = ['Completed', 'Failed', 'Canceled']

export function isTerminalStatus(status: JobStatus | undefined): boolean {
  return status !== undefined && TERMINAL_JOB_STATUSES.includes(status)
}

export const PAGE_STATUSES = ['Pending', 'Completed', 'Failed', 'Skipped'] as const
export const pageStatusSchema = z.enum(PAGE_STATUSES)
export type PageStatus = z.infer<typeof pageStatusSchema>

export const RENDER_MODES = ['Auto', 'Always', 'Never'] as const
export const renderModeSchema = z.enum(RENDER_MODES)
export type RenderMode = z.infer<typeof renderModeSchema>

export const FETCH_MODES = ['Static', 'Rendered'] as const
export const fetchModeSchema = z.enum(FETCH_MODES)
export type FetchMode = z.infer<typeof fetchModeSchema>

/** Optional features of this deployment (e.g. JavaScript rendering needs the Renderer service). */
export const capabilitiesSchema = z.object({
  jsRendering: z.boolean(),
})
export type Capabilities = z.infer<typeof capabilitiesSchema>

export const startCrawlResponseSchema = z.object({
  jobId: z.string().min(1),
})
export type StartCrawlResponse = z.infer<typeof startCrawlResponseSchema>

export const jobProgressSchema = z.object({
  pagesTotal: z.number().int().nonnegative(),
  pagesProcessed: z.number().int().nonnegative(),
  pagesFailed: z.number().int().nonnegative(),
  percent: z.number(),
})
export type JobProgress = z.infer<typeof jobProgressSchema>

export const jobSchema = z.object({
  jobId: z.string().min(1),
  url: z.string(),
  rootHost: z.string(),
  /** Host the start URL redirected to (e.g. www.example.com); its links count as internal too. */
  canonicalHost: z.string().nullable(),
  status: jobStatusSchema,
  maxDepth: z.number().int(),
  maxPages: z.number().int(),
  renderMode: renderModeSchema,
  jsRenderingDetected: z.boolean(),
  createdAt: isoDateTime,
  startedAt: isoDateTime.nullable(),
  completedAt: isoDateTime.nullable(),
  failureReason: z.string().nullable(),
  progress: jobProgressSchema,
})
export type Job = z.infer<typeof jobSchema>

export interface TreeNode {
  pageId: number
  url: string
  depth: number
  status: PageStatus
  /** How the page was fetched; null if it was never fetched (e.g. canceled while pending). */
  fetchMode: FetchMode | null
  httpStatus: number | null
  title: string | null
  totalLinks: number
  internalLinks: number
  externalLinks: number
  domainLinkRatio: number
  error: string | null
  children: TreeNode[]
}

export const treeNodeSchema: z.ZodType<TreeNode> = z.lazy(() =>
  z.object({
    pageId: z.number().int(),
    url: z.string(),
    depth: z.number().int().nonnegative(),
    status: pageStatusSchema,
    fetchMode: fetchModeSchema.nullable(),
    httpStatus: z.number().int().nullable(),
    title: z.string().nullable(),
    totalLinks: z.number().int().nonnegative(),
    internalLinks: z.number().int().nonnegative(),
    externalLinks: z.number().int().nonnegative(),
    domainLinkRatio: z.number().min(0).max(1),
    error: z.string().nullable(),
    children: z.array(treeNodeSchema),
  }),
)

export const jobTreeSchema = z.object({
  jobId: z.string().min(1),
  status: jobStatusSchema,
  root: treeNodeSchema.nullable(),
})
export type JobTree = z.infer<typeof jobTreeSchema>

export const pageLinkSchema = z.object({
  url: z.string(),
  isInternal: z.boolean(),
})
export type PageLink = z.infer<typeof pageLinkSchema>

export const pageLinksSchema = z.object({
  pageId: z.number().int(),
  url: z.string(),
  links: z.array(pageLinkSchema),
})
export type PageLinks = z.infer<typeof pageLinksSchema>

export const jobSummarySchema = z.object({
  jobId: z.string().min(1),
  url: z.string(),
  status: jobStatusSchema,
  createdAt: isoDateTime,
  startedAt: isoDateTime.nullable(),
  completedAt: isoDateTime.nullable(),
  failureReason: z.string().nullable(),
  pagesTotal: z.number().int().nonnegative(),
  pagesProcessed: z.number().int().nonnegative(),
})
export type JobSummary = z.infer<typeof jobSummarySchema>

export const jobListSchema = z.object({
  items: z.array(jobSummarySchema),
  nextCursor: z.string().nullable(),
})
export type JobList = z.infer<typeof jobListSchema>

/** RFC 9457 Problem Details (optionally with ASP.NET-style validation `errors`). */
export const problemDetailsSchema = z.looseObject({
  type: z.string().optional(),
  title: z.string().optional(),
  status: z.number().int().optional(),
  detail: z.string().optional(),
  instance: z.string().optional(),
  traceId: z.string().optional(),
  errors: z.record(z.string(), z.array(z.string())).optional(),
})
export type ProblemDetails = z.infer<typeof problemDetailsSchema>
