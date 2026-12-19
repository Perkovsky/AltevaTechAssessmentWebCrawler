import { formatRatioPercent } from '../../../lib/format'

interface LinkRatioProps {
  ratio: number
  internal: number
  total: number
}

/** Domain Link Ratio = internal links / total links, shown as percent + small bar. */
export function LinkRatio({ ratio, internal, total }: LinkRatioProps) {
  if (total === 0) {
    return <span className="link-ratio muted">No links found</span>
  }
  const percent = formatRatioPercent(ratio)
  return (
    <span className="link-ratio">
      <span className="link-ratio__bar" aria-hidden="true">
        <span
          className="link-ratio__fill"
          style={{ width: `${Math.min(1, Math.max(0, ratio)) * 100}%` }}
        />
      </span>
      <span>
        Domain link ratio <strong>{percent}</strong>{' '}
        <span className="muted">
          ({internal}/{total} internal)
        </span>
      </span>
    </span>
  )
}
