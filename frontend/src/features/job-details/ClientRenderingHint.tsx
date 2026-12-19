import { useQuery } from '@tanstack/react-query'
import { capabilitiesQueryOptions } from '../../api/queries'
import { RENDERER_COMPOSE_COMMAND } from '../../lib/rendering'

/**
 * Shown when a site builds its pages with JavaScript but the job did not render them, so an almost empty tree is
 * explained instead of looking like a crawler bug.
 */
export function ClientRenderingHint() {
  const jsRendering = useQuery(capabilitiesQueryOptions()).data?.jsRendering
  return (
    <div className="alert alert--warning hint" role="note">
      <p>
        <strong>This site builds its pages with JavaScript.</strong> It was crawled as plain HTML,
        so links that only JavaScript creates were not found.
      </p>
      {jsRendering === false ? (
        <p>
          JavaScript rendering is not available because the Renderer service is not running. Start
          the stack with it, then crawl again:{' '}
          <code className="break">{RENDERER_COMPOSE_COMMAND}</code>
        </p>
      ) : (
        <p>
          To see its links, crawl it again with <strong>JavaScript rendering</strong> set to Auto
          (under Advanced).
        </p>
      )}
    </div>
  )
}
