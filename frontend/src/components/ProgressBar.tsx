import { clampPercent } from '../lib/format'

interface ProgressBarProps {
  /** 0..100; `null` renders an indeterminate bar. */
  value: number | null
  label: string
  valueText?: string
  tone?: 'default' | 'success' | 'danger' | 'warning'
}

export function ProgressBar({ value, label, valueText, tone = 'default' }: ProgressBarProps) {
  const percent = value === null ? null : clampPercent(value)
  return (
    <div
      className={`progress progress--${tone}${percent === null ? ' progress--indeterminate' : ''}`}
      role="progressbar"
      aria-label={label}
      aria-valuemin={0}
      aria-valuemax={100}
      aria-valuenow={percent === null ? undefined : Math.round(percent)}
      aria-valuetext={valueText}
    >
      <div
        className="progress__fill"
        style={{ width: percent === null ? undefined : `${percent}%` }}
      />
    </div>
  )
}
