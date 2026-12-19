import type { TreeNode } from '../../../api/schemas'

export interface TreeStats {
  totalPages: number
  completed: number
  failed: number
  skipped: number
  pending: number
  /** Pages fetched with the headless browser (fetchMode "Rendered"). */
  rendered: number
  maxDepth: number
  /** Mean Domain Link Ratio over completed pages that have at least one link; null if none. */
  averageRatio: number | null
}

/** Single iterative pass over the tree (no recursion, safe for large/deep trees). */
export function computeTreeStats(root: TreeNode | null): TreeStats {
  const stats: TreeStats = {
    totalPages: 0,
    completed: 0,
    failed: 0,
    skipped: 0,
    pending: 0,
    rendered: 0,
    maxDepth: 0,
    averageRatio: null,
  }
  if (!root) return stats

  let ratioSum = 0
  let ratioCount = 0
  const stack: TreeNode[] = [root]
  for (let node = stack.pop(); node; node = stack.pop()) {
    stats.totalPages += 1
    stats.maxDepth = Math.max(stats.maxDepth, node.depth)
    if (node.fetchMode === 'Rendered') stats.rendered += 1
    switch (node.status) {
      case 'Completed':
        stats.completed += 1
        if (node.totalLinks > 0) {
          ratioSum += node.domainLinkRatio
          ratioCount += 1
        }
        break
      case 'Failed':
        stats.failed += 1
        break
      case 'Skipped':
        stats.skipped += 1
        break
      case 'Pending':
        stats.pending += 1
        break
    }
    stack.push(...node.children)
  }
  stats.averageRatio = ratioCount > 0 ? ratioSum / ratioCount : null
  return stats
}
