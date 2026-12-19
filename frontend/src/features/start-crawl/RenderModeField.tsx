import { useId, type Ref } from 'react'
import { RENDER_MODES, type RenderMode } from '../../api/schemas'

const RENDER_MODE_OPTIONS: Readonly<Record<RenderMode, { label: string; help: string }>> = {
  Auto: {
    label: 'Auto (recommended)',
    help: 'Plain HTML first; switches to a headless browser if the site turns out to be client-rendered.',
  },
  Always: {
    label: 'Always',
    help: 'Render every page in a headless browser — slowest, but finds links built by JavaScript.',
  },
  Never: {
    label: 'Never',
    help: 'Plain HTML only — fastest, but links created by JavaScript are not seen.',
  },
}

interface RenderModeFieldProps {
  value: RenderMode
  onChange: (value: RenderMode) => void
  error?: string | undefined
  /** Receives the currently selected radio (used to focus the group on errors). */
  ref?: Ref<HTMLInputElement>
}

/** "JavaScript rendering" radio group with per-option help text. */
export function RenderModeField({ value, onChange, error, ref }: RenderModeFieldProps) {
  const id = useId()
  const errorId = `${id}-error`
  return (
    <fieldset
      className={`field fieldset${error ? ' field--invalid' : ''}`}
      aria-describedby={error ? errorId : undefined}
    >
      <legend className="field__label">JavaScript rendering</legend>
      <div className="radio-group">
        {RENDER_MODES.map((mode) => {
          const optionId = `${id}-${mode}`
          const helpId = `${optionId}-help`
          const checked = value === mode
          return (
            <div key={mode} className="radio">
              <input
                ref={checked ? ref : undefined}
                type="radio"
                id={optionId}
                name="renderMode"
                value={mode}
                checked={checked}
                aria-describedby={helpId}
                aria-invalid={error ? true : undefined}
                onChange={() => {
                  onChange(mode)
                }}
              />
              <label htmlFor={optionId}>
                <span className="radio__label">{RENDER_MODE_OPTIONS[mode].label}</span>
                <span id={helpId} className="field__hint">
                  {RENDER_MODE_OPTIONS[mode].help}
                </span>
              </label>
            </div>
          )
        })}
      </div>
      {error && (
        <p id={errorId} className="field__error">
          {error}
        </p>
      )}
    </fieldset>
  )
}
