interface SkeletonProps {
  lines?: number
  label?: string
}

/** Placeholder block shown while content loads. Announced once via role=status. */
export function Skeleton({ lines = 3, label = 'Loading…' }: SkeletonProps) {
  return (
    <div className="skeleton" role="status" aria-busy="true">
      <span className="visually-hidden">{label}</span>
      {Array.from({ length: lines }, (_, index) => (
        <div key={index} className="skeleton__line" aria-hidden="true" />
      ))}
    </div>
  )
}
