import { describe, expect, it } from 'vitest'
import {
  clampPercent,
  formatDateTime,
  formatDuration,
  formatDurationBetween,
  formatRatioPercent,
  formatRelativeTime,
} from './format'
import { displayUrl, isHttpUrl, normalizeUrlInput } from './url'

describe('formatDuration', () => {
  it.each([
    [0, '0ms'],
    [850, '850ms'],
    [1_000, '1s'],
    [12_400, '12s'],
    [65_000, '1m 05s'],
    [3_725_000, '1h 02m'],
  ])('formats %i ms as %s', (ms, expected) => {
    expect(formatDuration(ms)).toBe(expected)
  })

  it('returns a dash for invalid input', () => {
    expect(formatDuration(-1)).toBe('—')
    expect(formatDuration(Number.NaN)).toBe('—')
  })
})

describe('formatDurationBetween', () => {
  it('computes the duration between two timestamps', () => {
    expect(formatDurationBetween('2026-01-01T00:00:00Z', '2026-01-01T00:00:12Z')).toBe('12s')
  })

  it('uses "now" for an open interval', () => {
    const now = new Date('2026-01-01T00:01:00Z')
    expect(formatDurationBetween('2026-01-01T00:00:00Z', null, now)).toBe('1m 00s')
  })

  it('returns null when not started', () => {
    expect(formatDurationBetween(null, null)).toBeNull()
  })
})

describe('formatRelativeTime', () => {
  const now = new Date('2026-01-01T12:00:00Z')

  it('says "just now" for very recent times', () => {
    expect(formatRelativeTime('2026-01-01T11:59:58Z', now)).toBe('just now')
  })

  it('uses the largest sensible unit', () => {
    expect(formatRelativeTime('2026-01-01T11:55:00Z', now)).toMatch(/5 minutes ago/)
    expect(formatRelativeTime('2026-01-01T09:00:00Z', now)).toMatch(/3 hours ago/)
  })

  it('handles missing values', () => {
    expect(formatRelativeTime(null, now)).toBe('')
  })
})

describe('formatDateTime', () => {
  it('returns a dash for null or invalid values', () => {
    expect(formatDateTime(null)).toBe('—')
    expect(formatDateTime('not a date')).toBe('—')
  })

  it('formats valid timestamps', () => {
    expect(formatDateTime('2026-12-19T10:00:00Z')).toMatch(/2026/)
  })
})

describe('formatRatioPercent / clampPercent', () => {
  it('formats ratios as percentages', () => {
    expect(formatRatioPercent(0)).toBe('0%')
    expect(formatRatioPercent(1)).toBe('100%')
    expect(formatRatioPercent(0.625)).toBe('62.5%')
    expect(formatRatioPercent(2 / 3)).toBe('66.7%')
  })

  it('clamps out-of-range values', () => {
    expect(formatRatioPercent(1.4)).toBe('100%')
    expect(clampPercent(-5)).toBe(0)
    expect(clampPercent(140)).toBe(100)
  })
})

describe('url helpers', () => {
  it('trims and adds https:// when the scheme is missing', () => {
    expect(normalizeUrlInput('  example.com/path ')).toBe('https://example.com/path')
    expect(normalizeUrlInput('http://example.com')).toBe('http://example.com')
    expect(normalizeUrlInput('//cdn.example.com')).toBe('https://cdn.example.com')
  })

  it('accepts only absolute http(s) URLs', () => {
    expect(isHttpUrl('https://example.com')).toBe(true)
    expect(isHttpUrl('http://localhost:8080/x')).toBe(true)
    expect(isHttpUrl('ftp://example.com')).toBe(false)
    expect(isHttpUrl('javascript:alert(1)')).toBe(false)
    expect(isHttpUrl('not a url')).toBe(false)
  })

  it('strips the scheme for display', () => {
    expect(displayUrl('https://example.com/')).toBe('example.com')
    expect(displayUrl('http://example.com/a')).toBe('example.com/a')
  })
})
