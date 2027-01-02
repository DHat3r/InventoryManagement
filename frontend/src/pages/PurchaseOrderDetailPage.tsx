import { useState, type FormEvent } from 'react'
import { Link, useParams } from 'react-router'
import { apiFetch } from '../api/client'
import type { PurchaseOrder } from '../api/types'
import { useAuth } from '../auth/AuthContext'
import { hasRole, PURCHASE_WRITERS } from '../auth/roles'
import StatusBadge from '../components/StatusBadge'
import { PURCHASE_STATUS } from '../components/statuses'
import StepTrack from '../components/StepTrack'
import { errorMessage } from '../utils/errors'
import { formatDateTime, formatMoney } from '../utils/format'
import { useResource } from '../utils/useResource'

const STEPS = ['Borrador', 'Enviada', 'Recibida parcial', 'Recibida']
const STEP_INDEX = { Borrador: 0, Enviada: 1, RecibidaParcial: 2, Recibida: 3 }

export default function PurchaseOrderDetailPage() {
  const { id } = useParams()
  const { user } = useAuth()
  const { data: order, error, loading, reload } = useResource<PurchaseOrder>(`/api/purchase-orders/${id}`)
  const [busy, setBusy] = useState(false)
  const [actionError, setActionError] = useState<string | null>(null)
  const [success, setSuccess] = useState<string | null>(null)

  if (loading) return <p>Cargando...</p>
  if (!order) {
    return (
      <div className="alert-error" role="alert">
        {error}
      </div>
    )
  }

  const canWrite = hasRole(user?.role, PURCHASE_WRITERS)
  const { status } = order
  const isDraft = status === 'Borrador'
  const canReceive = canWrite && (status === 'Enviada' || status === 'RecibidaParcial')
  const canCancel =
    canWrite && (isDraft || status === 'Enviada') && order.items.every((item) => item.receivedQuantity === 0)

  async function act(action: string, message: string, body?: unknown) {
    setBusy(true)
    setActionError(null)
    setSuccess(null)
    try {
      await apiFetch(`/api/purchase-orders/${id}/${action}`, { method: 'POST', body })
      setSuccess(message)
    } catch (err) {
      setActionError(errorMessage(err, 'No se pudo completar la acción'))
    }
    // También tras un error: la orden pudo cambiar desde otra sesión
    await reload()
    setBusy(false)
  }

  return (
    <div className="stack">
      <Link to="/compras" className="muted">
        ← Volver a compras
      </Link>
      <div className="page-head">
        <h1>
          OC-{order.id} <StatusBadge status={PURCHASE_STATUS[status]} />
        </h1>
        {canWrite && (
          <div className="toolbar">
            {isDraft && (
              <>
                <button type="button" className="btn" disabled={busy} onClick={() => act('send', 'Orden enviada')}>
                  Enviar
                </button>
                <Link to={`/compras/${order.id}/editar`} className="btn-secondary">
                  Editar
                </Link>
              </>
            )}
            {canCancel && (
              <button
                type="button"
                className="btn-secondary"
                disabled={busy}
                onClick={() => {
                  if (window.confirm(`¿Cancelar la orden OC-${order.id}? No se puede deshacer.`)) {
                    act('cancel', 'Orden cancelada')
                  }
                }}
              >
                Cancelar orden
              </button>
            )}
          </div>
        )}
      </div>

      {status !== 'Cancelada' && <StepTrack steps={STEPS} current={STEP_INDEX[status]} label="Avance de la orden" />}

      {(actionError || error) && (
        <div className="alert-error" role="alert">
          {actionError ?? error}
        </div>
      )}
      {success && (
        <div className="alert-success" role="status">
          {success}
        </div>
      )}

      <dl className="facts">
        <div>
          <dt>Proveedor</dt>
          <dd>{order.supplierName}</dd>
        </div>
        <div>
          <dt>Creada</dt>
          <dd>{formatDateTime(order.createdAt)}</dd>
        </div>
        {order.sentAt && (
          <div>
            <dt>Enviada</dt>
            <dd>{formatDateTime(order.sentAt)}</dd>
          </div>
        )}
        <div>
          <dt>Total</dt>
          <dd>{formatMoney(order.total)}</dd>
        </div>
        {order.notes && (
          <div>
            <dt>Notas</dt>
            <dd>{order.notes}</dd>
          </div>
        )}
      </dl>

      <div className="table-wrap">
        <table className="table">
          <thead>
            <tr>
              <th>Producto</th>
              <th className="num">Pedido</th>
              <th className="num">Recibido</th>
              <th className="num">Pendiente</th>
              <th className="num">Costo unitario</th>
              <th className="num">Subtotal</th>
            </tr>
          </thead>
          <tbody>
            {order.items.map((item) => (
              <tr key={item.productId}>
                <td>
                  {item.productName} <span className="muted">{item.productSKU}</span>
                </td>
                <td className="num">{item.quantity}</td>
                <td className="num">{item.receivedQuantity}</td>
                <td className="num">{item.quantity - item.receivedQuantity}</td>
                <td className="num">{formatMoney(item.unitCost)}</td>
                <td className="num">{formatMoney(item.subtotal)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      {canReceive && (
        // La key reinicia los campos con lo pendiente después de cada recepción
        <ReceiveForm
          key={order.updatedAt}
          order={order}
          busy={busy}
          onReceive={(items) => act('receive', 'Recepción registrada', { items })}
        />
      )}
    </div>
  )
}

function ReceiveForm({
  order,
  busy,
  onReceive,
}: {
  order: PurchaseOrder
  busy: boolean
  onReceive: (items: { productId: number; quantity: number }[]) => void
}) {
  const pending = order.items.filter((item) => item.receivedQuantity < item.quantity)
  const [quantities, setQuantities] = useState<Record<number, string>>(() =>
    Object.fromEntries(pending.map((item) => [item.productId, String(item.quantity - item.receivedQuantity)])),
  )
  const items = pending
    .map((item) => ({ productId: item.productId, quantity: Number(quantities[item.productId]) }))
    .filter((item) => item.quantity > 0)

  function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    onReceive(items)
  }

  return (
    <form className="card" onSubmit={handleSubmit}>
      <h2>Recibir</h2>
      <div className="form-grid">
        {pending.map((item) => (
          <div className="field" key={item.productId}>
            <label htmlFor={`receive-${item.productId}`}>
              {item.productName} (pendiente {item.quantity - item.receivedQuantity})
            </label>
            <input
              id={`receive-${item.productId}`}
              className="input"
              type="number"
              min={0}
              max={item.quantity - item.receivedQuantity}
              step={1}
              value={quantities[item.productId] ?? ''}
              onChange={(event) => setQuantities({ ...quantities, [item.productId]: event.target.value })}
            />
          </div>
        ))}
      </div>
      <button type="submit" className="btn" disabled={busy || items.length === 0}>
        {busy ? 'Registrando...' : 'Registrar recepción'}
      </button>
    </form>
  )
}
