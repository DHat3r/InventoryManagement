import { useState } from 'react'
import { Link } from 'react-router'
import type { PagedResult, PurchaseOrderListItem, Supplier } from '../api/types'
import { useAuth } from '../auth/AuthContext'
import { hasRole, PURCHASE_WRITERS } from '../auth/roles'
import Pagination from '../components/Pagination'
import StatusBadge from '../components/StatusBadge'
import { PURCHASE_STATUS } from '../components/statuses'
import { formatDateTime, formatMoney } from '../utils/format'
import { useResource } from '../utils/useResource'

const PAGE_SIZE = 20

export default function PurchaseOrdersPage() {
  const { user } = useAuth()
  const [status, setStatus] = useState('')
  const [supplierId, setSupplierId] = useState('')
  const [page, setPage] = useState(1)

  const params = new URLSearchParams({ page: String(page), pageSize: String(PAGE_SIZE) })
  if (status) params.set('status', status)
  if (supplierId) params.set('supplierId', supplierId)
  const { data, loading, error } = useResource<PagedResult<PurchaseOrderListItem>>(`/api/purchase-orders?${params}`)
  const suppliers = useResource<PagedResult<Supplier>>('/api/suppliers?pageSize=100')
  const orders = data?.data ?? []

  return (
    <>
      <div className="page-head">
        <h1>Compras</h1>
        {hasRole(user?.role, PURCHASE_WRITERS) && (
          <Link to="/compras/nueva" className="btn">
            Nueva orden
          </Link>
        )}
      </div>

      <div className="toolbar">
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
          {Object.entries(PURCHASE_STATUS).map(([value, info]) => (
            <option key={value} value={value}>
              {info.label}
            </option>
          ))}
        </select>
        <select
          className="select"
          aria-label="Filtrar por proveedor"
          value={supplierId}
          onChange={(event) => {
            setSupplierId(event.target.value)
            setPage(1)
          }}
        >
          <option value="">Todos los proveedores</option>
          {suppliers.data?.data.map((supplier) => (
            <option key={supplier.id} value={supplier.id}>
              {supplier.name}
            </option>
          ))}
        </select>
      </div>

      {(error || suppliers.error) && (
        <div className="alert-error" role="alert">
          {error ?? suppliers.error}
        </div>
      )}

      <div className="table-wrap">
        <table className="table">
          <thead>
            <tr>
              <th>Orden</th>
              <th>Proveedor</th>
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
                  {loading ? 'Cargando...' : 'No hay órdenes que coincidan'}
                </td>
              </tr>
            )}
            {orders.map((order) => (
              <tr key={order.id}>
                <td style={{ whiteSpace: 'nowrap' }}>
                  <Link to={`/compras/${order.id}`}>OC-{order.id}</Link>
                </td>
                <td>{order.supplierName}</td>
                <td>
                  <StatusBadge status={PURCHASE_STATUS[order.status]} />
                </td>
                <td className="num">{order.itemsCount}</td>
                <td className="num" style={{ whiteSpace: 'nowrap' }}>
                  {formatMoney(order.total)}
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
