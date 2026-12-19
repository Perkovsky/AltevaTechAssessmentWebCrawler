import { useState } from 'react'
import { getErrorMessage, isApiError } from '../../api/errors'
import { useCancelJob } from './useJob'

interface CancelJobButtonProps {
  jobId: string
}

/** Two-step (confirm) cancel control for Pending/Running jobs. */
export function CancelJobButton({ jobId }: CancelJobButtonProps) {
  const [confirming, setConfirming] = useState(false)
  const cancel = useCancelJob(jobId)

  const errorMessage = cancel.error
    ? isApiError(cancel.error) && cancel.error.isConflict
      ? 'This job has already finished and can no longer be canceled.'
      : getErrorMessage(cancel.error)
    : null

  return (
    <div className="cancel-job">
      {confirming ? (
        <div className="cancel-job__confirm" role="group" aria-label="Confirm cancellation">
          <span>Cancel this crawl?</span>
          <button
            type="button"
            className="button button--danger button--small"
            disabled={cancel.isPending}
            onClick={() => {
              cancel.mutate(undefined, {
                onSettled: () => {
                  setConfirming(false)
                },
              })
            }}
          >
            {cancel.isPending ? 'Canceling…' : 'Yes, cancel'}
          </button>
          <button
            type="button"
            className="button button--ghost button--small"
            disabled={cancel.isPending}
            onClick={() => {
              setConfirming(false)
            }}
            autoFocus
          >
            Keep running
          </button>
        </div>
      ) : (
        <button
          type="button"
          className="button button--danger-outline"
          onClick={() => {
            cancel.reset()
            setConfirming(true)
          }}
        >
          Cancel crawl
        </button>
      )}
      {errorMessage && (
        <p className="field__error" role="alert">
          {errorMessage}
        </p>
      )}
    </div>
  )
}
