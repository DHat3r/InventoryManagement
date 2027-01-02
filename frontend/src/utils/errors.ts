import { ApiError } from '../api/client'

// Muestra el mensaje de la API; si el error no viene de ella (red caída), usa el texto de respaldo.
export function errorMessage(err: unknown, fallback: string): string {
  return err instanceof ApiError ? err.message : fallback
}
