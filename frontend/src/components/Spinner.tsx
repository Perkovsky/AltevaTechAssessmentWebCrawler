interface SpinnerProps {
  label?: string
  size?: 'sm' | 'md'
}

export function Spinner({ label = 'Loading…', size = 'md' }: SpinnerProps) {
  return (
    <span className="spinner-wrap" role="status">
      <span className={`spinner spinner--${size}`} aria-hidden="true" />
      <span className="visually-hidden">{label}</span>
    </span>
  )
}

export function PageLoader({ label = 'Loading…' }: { label?: string }) {
  return (
    <div className="page-loader">
      <Spinner label={label} />
    </div>
  )
}
