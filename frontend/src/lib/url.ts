const SCHEME_PATTERN = /^[a-z][a-z\d+.-]*:\/\//i

/**
 * Trims the input and prefixes `https://` when no scheme is present
 * (so "example.com" becomes "https://example.com").
 */
export function normalizeUrlInput(input: string): string {
  const trimmed = input.trim()
  if (trimmed.length === 0) return trimmed
  if (SCHEME_PATTERN.test(trimmed)) return trimmed
  if (trimmed.startsWith('//')) return `https:${trimmed}`
  return `https://${trimmed}`
}

/** True for absolute http(s) URLs with a host. */
export function isHttpUrl(value: string): boolean {
  if (!URL.canParse(value)) return false
  const url = new URL(value)
  return (url.protocol === 'http:' || url.protocol === 'https:') && url.hostname.length > 0
}

/** Strips the scheme for compact display, e.g. "https://a.com/b" → "a.com/b". */
export function displayUrl(value: string): string {
  return value.replace(/^https?:\/\//i, '').replace(/\/$/, '')
}
