import type { PagedResult } from '../api/types'

type PaginationProps = {
  result: PagedResult<unknown>
  onChange: (page: number) => void
}

export default function Pagination({ result, onChange }: PaginationProps) {
  return (
    <div className="pagination">
      <button
        type="button"
        className="btn-secondary"
        disabled={!result.hasPreviousPage}
        onClick={() => onChange(result.page - 1)}
      >
        Anterior
      </button>
      <span className="muted">
        Página {result.page} de {Math.max(result.totalPages, 1)}
      </span>
      <button
        type="button"
        className="btn-secondary"
        disabled={!result.hasNextPage}
        onClick={() => onChange(result.page + 1)}
      >
        Siguiente
      </button>
    </div>
  )
}
