const dateTimeFormatter = new Intl.DateTimeFormat(undefined, {
  dateStyle: 'medium',
  timeStyle: 'medium',
})

const relativeTimeFormatter = new Intl.RelativeTimeFormat(undefined, { numeric: 'auto' })

const integerFormatter = new Intl.NumberFormat()

function toDate(value: string | Date): Date | null {
  const date = value instanceof Date ? value : new Date(value)
  return Number.isNaN(date.getTime()) ? null : date
}

/** Local, human-readable date + time, e.g. "Dec 19, 2026, 12:08:45 PM". */
export function formatDateTime(value: string | null | undefined): string {
  if (!value) return '—'
  const date = toDate(value)
  return date ? dateTimeFormatter.format(date) : '—'
}

const RELATIVE_UNITS: readonly [Intl.RelativeTimeFormatUnit, number][] = [
  ['year', 365 * 24 * 60 * 60],
  ['month', 30 * 24 * 60 * 60],
  ['week', 7 * 24 * 60 * 60],
  ['day', 24 * 60 * 60],
  ['hour', 60 * 60],
  ['minute', 60],
  ['second', 1],
]

/** Relative time from `now`, e.g. "5 minutes ago" or "in 2 hours". */
export function formatRelativeTime(
  value: string | null | undefined,
  now: Date = new Date(),
): string {
  if (!value) return ''
  const date = toDate(value)
  if (!date) return ''
  const diffSeconds = Math.round((date.getTime() - now.getTime()) / 1000)
  if (Math.abs(diffSeconds) < 5) return 'just now'
  for (const [unit, secondsInUnit] of RELATIVE_UNITS) {
    if (Math.abs(diffSeconds) >= secondsInUnit || unit === 'second') {
      return relativeTimeFormatter.format(Math.round(diffSeconds / secondsInUnit), unit)
    }
  }
  return ''
}

/** Compact duration, e.g. "850ms", "12s", "3m 05s", "1h 02m". */
export function formatDuration(milliseconds: number): string {
  if (!Number.isFinite(milliseconds) || milliseconds < 0) return '—'
  if (milliseconds < 1000) return `${Math.round(milliseconds)}ms`
  const totalSeconds = Math.round(milliseconds / 1000)
  const hours = Math.floor(totalSeconds / 3600)
  const minutes = Math.floor((totalSeconds % 3600) / 60)
  const seconds = totalSeconds % 60
  const pad = (n: number) => n.toString().padStart(2, '0')
  if (hours > 0) return `${hours}h ${pad(minutes)}m`
  if (minutes > 0) return `${minutes}m ${pad(seconds)}s`
  return `${seconds}s`
}

/** Duration between two ISO timestamps; `end` defaults to `now` (for in-flight jobs). */
export function formatDurationBetween(
  start: string | null | undefined,
  end: string | null | undefined,
  now: Date = new Date(),
): string | null {
  if (!start) return null
  const startDate = toDate(start)
  const endDate = end ? toDate(end) : now
  if (!startDate || !endDate) return null
  return formatDuration(Math.max(0, endDate.getTime() - startDate.getTime()))
}

/** Ratio in [0, 1] to a percent string, e.g. 0.4567 → "45.7%". */
export function formatRatioPercent(ratio: number, fractionDigits = 1): string {
  if (!Number.isFinite(ratio)) return '—'
  const clamped = Math.min(1, Math.max(0, ratio))
  const percent = clamped * 100
  const digits = Number.isInteger(percent) ? 0 : fractionDigits
  return `${percent.toFixed(digits)}%`
}

export function formatInteger(value: number): string {
  return integerFormatter.format(value)
}

export function clampPercent(value: number): number {
  if (!Number.isFinite(value)) return 0
  return Math.min(100, Math.max(0, value))
}

/** "1 page" / "3 pages". */
export function pluralize(count: number, singular: string, plural = `${singular}s`): string {
  return `${formatInteger(count)} ${count === 1 ? singular : plural}`
}
