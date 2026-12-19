import type { Job, TreeNode } from '../api/schemas'

export const JOB_ID = '7f8c1c4e-3c1a-4b9a-9a39-1f0b6f4b2a10'

export function makeJob(overrides: Partial<Job> = {}): Job {
  return {
    jobId: JOB_ID,
    url: 'https://example.com',
    rootHost: 'example.com',
    status: 'Completed',
    maxDepth: 2,
    maxPages: 200,
    renderMode: 'Auto',
    jsRenderingDetected: false,
    canonicalHost: null,
    createdAt: '2026-12-19T10:00:00Z',
    startedAt: '2026-12-19T10:00:01Z',
    completedAt: '2026-12-19T10:00:13Z',
    failureReason: null,
    progress: { pagesTotal: 4, pagesProcessed: 4, pagesFailed: 1, percent: 100 },
    ...overrides,
  }
}

let nextPageId = 1

export function makeNode(url: string, depth: number, overrides: Partial<TreeNode> = {}): TreeNode {
  return {
    pageId: nextPageId++,
    url,
    depth,
    status: 'Completed',
    fetchMode: 'Static',
    httpStatus: 200,
    title: null,
    totalLinks: 4,
    internalLinks: 3,
    externalLinks: 1,
    domainLinkRatio: 0.75,
    error: null,
    children: [],
    ...overrides,
  }
}

/** root → (about → team → people), (broken) */
export function makeTree(): TreeNode {
  const people = makeNode('https://example.com/about/team/people', 3, {
    title: 'People',
    fetchMode: 'Rendered',
  })
  const team = makeNode('https://example.com/about/team', 2, { title: 'Team', children: [people] })
  const about = makeNode('https://example.com/about', 1, { title: 'About us', children: [team] })
  const broken = makeNode('https://example.com/broken', 1, {
    status: 'Failed',
    httpStatus: 500,
    totalLinks: 0,
    internalLinks: 0,
    externalLinks: 0,
    domainLinkRatio: 0,
    error: 'Server returned 500',
  })
  return makeNode('https://example.com/', 0, {
    pageId: 1000,
    title: 'Example home',
    totalLinks: 8,
    internalLinks: 5,
    externalLinks: 3,
    domainLinkRatio: 0.625,
    children: [about, broken],
  })
}
