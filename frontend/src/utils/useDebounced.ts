import { useEffect, useState } from 'react'

// Devuelve el valor recién cuando deja de cambiar, para no consultar en cada tecla.
export function useDebounced(value: string, delayMs = 300): string {
  const [debounced, setDebounced] = useState(value)

  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), delayMs)
    return () => clearTimeout(timer)
  }, [value, delayMs])

  return debounced
}
