import { z } from 'zod'
import type { StartCrawlRequest } from '../../api/jobs'
import { renderModeSchema, type RenderMode } from '../../api/schemas'
import { isHttpUrl, normalizeUrlInput } from '../../lib/url'

export const CRAWL_LIMITS = {
  maxDepth: { min: 0, max: 5, default: 2 },
  maxPages: { min: 1, max: 1000, default: 200 },
} as const

export type StartCrawlTextField = 'url' | 'maxDepth' | 'maxPages'
export type StartCrawlField = StartCrawlTextField | 'renderMode'

/** Raw form state: inputs always hold strings. */
export interface StartCrawlFormValues {
  url: string
  maxDepth: string
  maxPages: string
  renderMode: RenderMode
}

export const DEFAULT_FORM_VALUES: StartCrawlFormValues = {
  url: '',
  maxDepth: String(CRAWL_LIMITS.maxDepth.default),
  maxPages: String(CRAWL_LIMITS.maxPages.default),
  renderMode: 'Auto',
}

const optionalIntInRange = (label: string, min: number, max: number) =>
  z
    .string()
    .trim()
    .refine((value) => value === '' || /^\d+$/.test(value), {
      error: `${label} must be a whole number.`,
      abort: true,
    })
    .transform((value) => (value === '' ? undefined : Number(value)))
    .refine((value) => value === undefined || (value >= min && value <= max), {
      error: `${label} must be between ${min} and ${max}.`,
    })

const startCrawlFormSchema = z.object({
  url: z
    .string()
    .trim()
    .min(1, { error: 'Enter a URL to crawl.', abort: true })
    .transform(normalizeUrlInput)
    .refine(isHttpUrl, { error: 'Enter a valid http(s) URL, e.g. https://example.com.' }),
  maxDepth: optionalIntInRange('Max depth', CRAWL_LIMITS.maxDepth.min, CRAWL_LIMITS.maxDepth.max),
  maxPages: optionalIntInRange('Max pages', CRAWL_LIMITS.maxPages.min, CRAWL_LIMITS.maxPages.max),
  renderMode: renderModeSchema,
})

export type StartCrawlFieldErrors = Partial<Record<StartCrawlField, string>>

export type ValidationResult =
  { success: true; data: StartCrawlRequest } | { success: false; errors: StartCrawlFieldErrors }

export function validateStartCrawl(values: StartCrawlFormValues): ValidationResult {
  const result = startCrawlFormSchema.safeParse(values)
  if (result.success) {
    const { url, maxDepth, maxPages, renderMode } = result.data
    // renderMode is always sent explicitly (the server default is also "Auto").
    const data: StartCrawlRequest = { url, renderMode }
    if (maxDepth !== undefined) data.maxDepth = maxDepth
    if (maxPages !== undefined) data.maxPages = maxPages
    return { success: true, data }
  }

  const errors: StartCrawlFieldErrors = {}
  for (const issue of result.error.issues) {
    const field = issue.path[0] as StartCrawlField | undefined
    if (field && !(field in errors)) errors[field] = issue.message
  }
  return { success: false, errors }
}
