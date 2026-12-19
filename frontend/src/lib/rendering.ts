/** Starts the stack with the optional Renderer service (see compose.rendering.yaml and the README). */
export const RENDERER_COMPOSE_COMMAND =
  'docker compose -f docker-compose.yml -f compose.rendering.yaml up -d'
