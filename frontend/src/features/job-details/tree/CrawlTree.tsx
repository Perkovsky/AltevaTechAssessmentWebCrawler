import { useState } from 'react'
import type { TreeNode } from '../../../api/schemas'
import { TreeNodeItem } from './TreeNodeItem'

/** Levels expanded by default (root + its children are open → 3 levels visible). */
export const DEFAULT_EXPAND_LEVEL = 2

interface CrawlTreeProps {
  jobId: string
  root: TreeNode
}

interface ExpandState {
  expandLevel: number
  /** Bumped on "expand/collapse all" to remount nodes with fresh local state. */
  generation: number
}

export function CrawlTree({ jobId, root }: CrawlTreeProps) {
  const [state, setState] = useState<ExpandState>({
    expandLevel: DEFAULT_EXPAND_LEVEL,
    generation: 0,
  })

  const applyAll = (expandLevel: number) => {
    setState((previous) => ({ expandLevel, generation: previous.generation + 1 }))
  }

  return (
    <div className="tree-wrapper">
      <div className="toolbar" role="toolbar" aria-label="Tree controls">
        <button
          type="button"
          className="button button--small button--ghost"
          onClick={() => {
            applyAll(Number.POSITIVE_INFINITY)
          }}
        >
          Expand all
        </button>
        <button
          type="button"
          className="button button--small button--ghost"
          onClick={() => {
            applyAll(0)
          }}
        >
          Collapse all
        </button>
      </div>
      <ul key={state.generation} className="tree" aria-label="Crawled pages">
        <TreeNodeItem node={root} jobId={jobId} level={0} expandLevel={state.expandLevel} />
      </ul>
    </div>
  )
}
