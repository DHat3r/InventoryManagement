import { useState } from 'react'
import { Link } from 'react-router'
import type { OrderListItem, PagedResult } from '../api/types'
import { useAuth } from '../auth/AuthContext'
import { hasRole, ORDER_WRITERS } from '../auth/roles'
import Pagination from '../components/Pagination'
import StatusBadge from '../components/StatusBadge'
import { ORDER_STATUS } from '../components/statuses'
import { formatDateTime, formatOptionalMoney } from '../utils/format'
import { useDebounced } from '../utils/useDebounced'
import { useResource } from '../utils/useResource'

const PAGE_SIZE = 20

export default function OrdersPage() {
  const { user } = useAuth()
  const [searchText, setSearchText] = useState('')
  const [status, setStatus] = useState('')
  const [page, setPage] = useState(1)
  const search = useDebounced(searchText.trim())

  const params = new URLSearchParams({ page: String(page), pageSize: String(PAGE_SIZE) })
  if (status) params.set('status', status)
  if (search) params.set('search', search)
  const { data, loading, error } = useResource<PagedResult<OrderListItem>>(`/api/orders?${params}`)
  const orders = data?.data ?? []

  return (
    <>
      <div className="page-head">
        <h1>Pedidos</h1>
        {hasRole(user?.role, ORDER_WRITERS) && (
          <Link to="/pedidos/nuevo" className="btn">
            Nuevo pedido
          </Link>
        )}
      </div>

      <div className="toolbar">
        <input
          className="input"
          type="search"
          aria-label="Buscar pedido"
          placeholder="Buscar por cliente"
          value={searchText}
          onChange={(event) => {
            setSearchText(event.target.value)
            setPage(1)
          }}
        />
        <select
          className="select"
          aria-label="Filtrar por estado"
          value={status}
          onChange={(event) => {
            setStatus(event.target.value)
            setPage(1)
          }}
        >
          <option value="">Todos los estados</option>
          {Object.entries(ORDER_STATUS).map(([value, info]) => (
            <option key={value} value={value}>
              {info.label}
            </option>
          ))}
        </select>
      </div>

      {error && (
        <div className="alert-error" role="alert">
          {error}
        </div>
      )}
      {orders.some((order) => order.total === null) && <p className="muted">Tu rol no ve precios de venta.</p>}

      <div className="table-wrap">
        <table className="table">
          <thead>
            <tr>
              <th>Pedido</th>
              <th>Cliente</th>
              <th>Estado</th>
              <th className="num">Ítems</th>
              <th className="num">Total</th>
              <th>Fecha</th>
            </tr>
          </thead>
          <tbody>
            {(loading || (!error && orders.length === 0)) && (
              <tr>
                <td colSpan={6} className="muted">
                  {loading ? 'Cargando...' : 'No hay pedidos que coincidan'}
                </td>
              </tr>
            )}
            {orders.map((order) => (
              <tr key={order.id}>
                <td>
                  <Link to={`/pedidos/${order.id}`}>#{order.id}</Link>
                </td>
                <td>{order.customerName}</td>
                <td>
                  <StatusBadge status={ORDER_STATUS[order.status]} />
                </td>
                <td className="num">{order.itemsCount}</td>
                <td className="num" style={{ whiteSpace: 'nowrap' }}>
                  {formatOptionalMoney(order.total)}
                </td>
                <td style={{ whiteSpace: 'nowrap' }}>{formatDateTime(order.createdAt)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {data && <Pagination result={data} onChange={setPage} />}
    </>
  )
}
