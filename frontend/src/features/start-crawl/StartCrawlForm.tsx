import { useRef, useState, type ChangeEvent, type SubmitEvent } from 'react'
import { getErrorMessage, isApiError } from '../../api/errors'
import type { StartCrawlRequest } from '../../api/jobs'
import { FormField } from './FormField'
import { RENDERER_COMPOSE_COMMAND } from '../../lib/rendering'
import { RenderModeField } from './RenderModeField'
import {
  CRAWL_LIMITS,
  DEFAULT_FORM_VALUES,
  validateStartCrawl,
  type StartCrawlField,
  type StartCrawlFieldErrors,
  type StartCrawlFormValues,
  type StartCrawlTextField,
} from './validation'

const FIELDS: readonly StartCrawlField[] = ['url', 'maxDepth', 'maxPages', 'renderMode']
/** Fields rendered inside the collapsed "Advanced" section. */
const ADVANCED_FIELDS: readonly StartCrawlField[] = ['maxPages', 'renderMode']

interface StartCrawlFormProps {
  onSubmit: (request: StartCrawlRequest) => void
  isPending: boolean
  /** Error from the last submission (server validation, rate limit, network…). */
  submitError: unknown
  /** False when the server has no Renderer: the rendering options are replaced by a note. */
  jsRenderingAvailable?: boolean
}

function serverFieldErrors(error: unknown): StartCrawlFieldErrors {
  if (!isApiError(error)) return {}
  const result: StartCrawlFieldErrors = {}
  for (const field of FIELDS) {
    const messages = error.fieldErrors[field]
    if (messages && messages.length > 0) result[field] = messages.join(' ')
  }
  return result
}

/** Validation messages for fields the form does not render (shown in the general alert). */
function unmappedServerErrors(error: unknown): string[] {
  if (!isApiError(error)) return []
  return Object.entries(error.fieldErrors)
    .filter(([field]) => !FIELDS.includes(field as StartCrawlField))
    .flatMap(([, messages]) => messages)
}

export function StartCrawlForm({
  onSubmit,
  isPending,
  submitError,
  jsRenderingAvailable = true,
}: StartCrawlFormProps) {
  const [values, setValues] = useState<StartCrawlFormValues>(DEFAULT_FORM_VALUES)
  const [clientErrors, setClientErrors] = useState<StartCrawlFieldErrors>({})
  const [advancedOpen, setAdvancedOpen] = useState(false)
  const inputRefs = useRef<Partial<Record<StartCrawlField, HTMLInputElement | null>>>({})
  const advancedRef = useRef<HTMLDetailsElement>(null)

  const serverErrors = serverFieldErrors(submitError)
  const errorFor = (field: StartCrawlField) => clientErrors[field] ?? serverErrors[field]
  // Keep "Advanced" open when the server rejected a field hidden inside it.
  const advancedIsOpen = advancedOpen || ADVANCED_FIELDS.some((field) => serverErrors[field])

  const generalErrors: string[] = []
  if (submitError !== null && submitError !== undefined) {
    const extra = unmappedServerErrors(submitError)
    if (isApiError(submitError) && submitError.isValidation) {
      generalErrors.push(...extra)
    } else {
      generalErrors.push(getErrorMessage(submitError))
    }
  }

  const update = (field: StartCrawlTextField) => (event: ChangeEvent<HTMLInputElement>) => {
    const { value } = event.target
    setValues((previous) => ({ ...previous, [field]: value }))
    if (clientErrors[field]) {
      setClientErrors((previous) => ({ ...previous, [field]: undefined }))
    }
  }

  const handleSubmit = (event: SubmitEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (isPending) return
    const result = validateStartCrawl(values)
    if (!result.success) {
      setClientErrors(result.errors)
      if (ADVANCED_FIELDS.some((field) => result.errors[field]) && advancedRef.current) {
        // Open synchronously so the invalid field inside can receive focus.
        advancedRef.current.open = true
        setAdvancedOpen(true)
      }
      const firstInvalid = FIELDS.find((field) => result.errors[field])
      if (firstInvalid) inputRefs.current[firstInvalid]?.focus()
      return
    }
    setClientErrors({})
    setValues((previous) => ({ ...previous, url: result.data.url }))
    onSubmit(jsRenderingAvailable ? result.data : { ...result.data, renderMode: 'Never' })
  }

  return (
    <form className="card form" onSubmit={handleSubmit} noValidate aria-busy={isPending}>
      <FormField
        ref={(element) => {
          inputRefs.current.url = element
        }}
        label="Website URL"
        hint="Absolute http(s) URL. https:// is added if you omit the scheme."
        name="url"
        type="text"
        inputMode="url"
        autoComplete="url"
        autoCapitalize="none"
        spellCheck={false}
        placeholder="https://example.com"
        required
        value={values.url}
        onChange={update('url')}
        error={errorFor('url')}
      />

      <FormField
        ref={(element) => {
          inputRefs.current.maxDepth = element
        }}
        label="Max depth"
        hint={`How many link levels to follow from the start page (${CRAWL_LIMITS.maxDepth.min}–${CRAWL_LIMITS.maxDepth.max}).`}
        name="maxDepth"
        type="number"
        inputMode="numeric"
        min={CRAWL_LIMITS.maxDepth.min}
        max={CRAWL_LIMITS.maxDepth.max}
        step={1}
        className="input--narrow"
        value={values.maxDepth}
        onChange={update('maxDepth')}
        error={errorFor('maxDepth')}
      />

      <details
        ref={advancedRef}
        className="disclosure"
        open={advancedIsOpen}
        onToggle={(event) => {
          setAdvancedOpen(event.currentTarget.open)
        }}
      >
        <summary>Advanced</summary>
        <FormField
          ref={(element) => {
            inputRefs.current.maxPages = element
          }}
          label="Max pages"
          hint={`Upper bound on pages fetched (${CRAWL_LIMITS.maxPages.min}–${CRAWL_LIMITS.maxPages.max}).`}
          name="maxPages"
          type="number"
          inputMode="numeric"
          min={CRAWL_LIMITS.maxPages.min}
          max={CRAWL_LIMITS.maxPages.max}
          step={1}
          className="input--narrow"
          value={values.maxPages}
          onChange={update('maxPages')}
          error={errorFor('maxPages')}
        />
        {jsRenderingAvailable ? (
          <RenderModeField
            ref={(element) => {
              inputRefs.current.renderMode = element
            }}
            value={values.renderMode}
            onChange={(renderMode) => {
              setValues((previous) => ({ ...previous, renderMode }))
            }}
            error={errorFor('renderMode')}
          />
        ) : (
          <div className="field">
            <span className="field__label">JavaScript rendering</span>
            <p className="field__hint" role="note">
              Not available on this server: the Renderer service is not running. Pages are crawled
              as plain HTML, so links that only JavaScript creates are not found. To enable it,
              start the stack with: <code className="break">{RENDERER_COMPOSE_COMMAND}</code>
            </p>
          </div>
        )}
      </details>

      {generalErrors.length > 0 && (
        <div className="alert alert--danger" role="alert">
          {generalErrors.map((message) => (
            <p key={message}>{message}</p>
          ))}
        </div>
      )}

      <div className="form__actions">
        <button type="submit" className="button button--primary" disabled={isPending}>
          {isPending ? 'Starting…' : 'Start crawl'}
        </button>
      </div>
    </form>
  )
}
