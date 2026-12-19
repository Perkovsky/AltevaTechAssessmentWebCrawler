import { memo, useId, useState } from 'react'
import type { TreeNode } from '../../../api/schemas'
import { ExternalLink } from '../../../components/ExternalLink'
import { StatusBadge } from '../../../components/StatusBadge'
import { displayUrl } from '../../../lib/url'
import { LinkRatio } from './LinkRatio'
import { PageLinksList } from './PageLinksList'

interface TreeNodeItemProps {
  node: TreeNode
  jobId: string
  /** Nesting level in the rendered tree (root = 0). */
  level: number
  /** Nodes with `level < expandLevel` start expanded. */
  expandLevel: number
}

/**
 * One page in the crawl tree. Memoized with local expand state so toggling a node only
 * re-renders that subtree; collapsed children are not rendered at all.
 */
export const TreeNodeItem = memo(function TreeNodeItem({
  node,
  jobId,
  level,
  expandLevel,
}: TreeNodeItemProps) {
  const [expanded, setExpanded] = useState(level < expandLevel)
  const [showLinks, setShowLinks] = useState(false)
  const id = useId()
  const childrenId = `${id}-children`
  const linksId = `${id}-links`
  const hasChildren = node.children.length > 0
  const label = displayUrl(node.url)

  return (
    <li className="tree-node">
      <div className="tree-node__row">
        {hasChildren ? (
          <button
            type="button"
            className="tree-node__toggle"
            aria-expanded={expanded}
            aria-controls={expanded ? childrenId : undefined}
            aria-label={`${expanded ? 'Collapse' : 'Expand'} ${node.children.length} child pages of ${label}`}
            onClick={() => {
              setExpanded((value) => !value)
            }}
          >
            <span aria-hidden="true">{expanded ? '▾' : '▸'}</span>
          </button>
        ) : (
          <span className="tree-node__spacer" aria-hidden="true" />
        )}

        <div className="tree-node__body">
          <div className="tree-node__heading">
            <ExternalLink href={node.url} className="tree-node__url">
              {label}
            </ExternalLink>
            <StatusBadge status={node.status} label="Page status" />
            {node.httpStatus !== null && <span className="tag">HTTP {node.httpStatus}</span>}
            {node.fetchMode === 'Rendered' && (
              <span
                className="tag tag--rendered"
                title="Fetched with a headless browser because the page builds its content with JavaScript"
              >
                JS rendered
                <span className="visually-hidden">
                  {' '}
                  (fetched with a headless browser because the page builds its content with
                  JavaScript)
                </span>
              </span>
            )}
            <span className="tag">Depth {node.depth}</span>
            {hasChildren && <span className="tag tag--muted">{node.children.length} children</span>}
          </div>

          {node.title && <p className="tree-node__title">{node.title}</p>}

          {node.status === 'Completed' && (
            <LinkRatio
              ratio={node.domainLinkRatio}
              internal={node.internalLinks}
              total={node.totalLinks}
            />
          )}

          {node.error && <p className="tree-node__error">{node.error}</p>}

          {node.totalLinks > 0 && (
            <button
              type="button"
              className="button button--link button--small"
              aria-expanded={showLinks}
              aria-controls={showLinks ? linksId : undefined}
              onClick={() => {
                setShowLinks((value) => !value)
              }}
            >
              {showLinks ? 'Hide links' : `Show links (${node.totalLinks})`}
            </button>
          )}
          {showLinks && <PageLinksList id={linksId} jobId={jobId} pageId={node.pageId} />}
        </div>
      </div>

      {hasChildren && expanded && (
        <ul id={childrenId} className="tree__children">
          {node.children.map((child) => (
            <TreeNodeItem
              key={child.pageId}
              node={child}
              jobId={jobId}
              level={level + 1}
              expandLevel={expandLevel}
            />
          ))}
        </ul>
      )}
    </li>
  )
})
