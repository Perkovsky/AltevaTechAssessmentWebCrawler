import { useMemo } from 'react'
import type { TreeNode } from '../../../api/schemas'
import { formatInteger, formatRatioPercent } from '../../../lib/format'
import { computeTreeStats } from './treeStats'

export function TreeSummary({ root }: { root: TreeNode }) {
  const stats = useMemo(() => computeTreeStats(root), [root])
  return (
    <dl className="stats">
      <div className="stats__item">
        <dt>Pages in tree</dt>
        <dd>{formatInteger(stats.totalPages)}</dd>
      </div>
      <div className="stats__item">
        <dt>Crawled</dt>
        <dd>{formatInteger(stats.completed)}</dd>
      </div>
      <div className="stats__item">
        <dt>Failed</dt>
        <dd>{formatInteger(stats.failed)}</dd>
      </div>
      <div className="stats__item">
        <dt>Skipped (non-HTML)</dt>
        <dd>{formatInteger(stats.skipped)}</dd>
      </div>
      {stats.rendered > 0 && (
        <div className="stats__item">
          <dt>JS rendered</dt>
          <dd>{formatInteger(stats.rendered)}</dd>
        </div>
      )}
      <div className="stats__item">
        <dt>Average domain link ratio</dt>
        <dd>{stats.averageRatio === null ? '—' : formatRatioPercent(stats.averageRatio)}</dd>
      </div>
    </dl>
  )
}
