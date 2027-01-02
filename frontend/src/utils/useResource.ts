import { useEffect, useState } from 'react'
import { apiFetch } from '../api/client'
import { errorMessage } from './errors'

type State<T> = { url: string; data: T | null; error: string | null }

// GET de una URL (null: no pide nada). Ignora las respuestas viejas si la URL cambia antes de que lleguen.
export function useResource<T>(url: string | null) {
  const [state, setState] = useState<State<T>>({ url: '', data: null, error: null })

  useEffect(() => {
    if (url === null) return
    let cancelled = false
    apiFetch<T>(url)
      .then((data) => {
        if (!cancelled) setState({ url, data, error: null })
      })
      .catch((err: unknown) => {
        if (!cancelled) setState({ url, data: null, error: errorMessage(err, 'No se pudieron cargar los datos') })
      })
    return () => {
      cancelled = true
    }
  }, [url])

  // Vuelve a pedir la misma URL sin borrar lo que ya se ve
  async function reload() {
    if (url === null) return
    try {
      const data = await apiFetch<T>(url)
      setState({ url, data, error: null })
    } catch (err) {
      setState((current) => ({ ...current, error: errorMessage(err, 'No se pudieron cargar los datos') }))
    }
  }

  const isCurrent = url !== null && state.url === url
  return {
    data: isCurrent ? state.data : null,
    error: isCurrent ? state.error : null,
    loading: url !== null && !isCurrent,
    reload,
  }
}
