/// <reference types="vite/client" />

interface ImportMetaEnv {
  /** Optional absolute API origin baked in at build time. Empty = same origin. */
  readonly VITE_API_BASE_URL?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
