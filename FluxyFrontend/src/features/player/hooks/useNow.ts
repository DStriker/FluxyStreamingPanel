import { useEffect, useState } from 'react'

const DEFAULT_TICK_MS = 30_000

/**
 * A local ticking clock for current-programme and archive-window checks.
 *
 * It is a timer only, never a fetch: the full EPG is already loaded, so the clock decides
 * which loaded row is current and whether a custom archive window is still in the past.
 */
export default function useNow(intervalMs = DEFAULT_TICK_MS): number {
  const [now, setNow] = useState(() => Date.now())

  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), intervalMs)

    return () => clearInterval(timer)
  }, [intervalMs])

  return now
}
