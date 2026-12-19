import type { ReactNode } from 'react'

interface ExternalLinkProps {
  href: string
  children?: ReactNode
  className?: string
}

/** Opens in a new tab without leaking `window.opener` or the referrer. */
export function ExternalLink({ href, children, className }: ExternalLinkProps) {
  return (
    <a href={href} target="_blank" rel="noopener noreferrer" className={className}>
      {children ?? href}
      <span className="visually-hidden"> (opens in a new tab)</span>
    </a>
  )
}
