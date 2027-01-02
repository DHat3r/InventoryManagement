import { useEffect, useEffectEvent, useState } from 'react'
import { Link, useParams } from 'react-router'
import { apiFetch } from '../api/client'
import type { Order } from '../api/types'
import { useAuth } from '../auth/AuthContext'
import { hasRole, ORDER_WRITERS } from '../auth/roles'
import StatusBadge from '../components/StatusBadge'
import { ORDER_STATUS } from '../components/statuses'
import StepTrack from '../components/StepTrack'
import { errorMessage } from '../utils/errors'
import { formatDateTime, formatOptionalMoney } from '../utils/format'
import { useResource } from '../utils/useResource'

const POLL_MS = 1500
const POLL_LIMIT_MS = 30_000
const STEPS = ['Borrador', 'En proceso', 'Confirmado', 'Despachado']
const STEP_INDEX = { Borrador: 0, EnProceso: 1, SinStock: 1, Confirmado: 2, Despachado: 3 }

export default function OrderDetailPage() {
  const { id } = useParams()
  const { user } = useAuth()
  const { data: order, error, loading, reload } = useResource<Order>(`/api/orders/${id}`)
  const [busy, setBusy] = useState(false)
  const [actionError, setActionError] = useState<string | null>(null)
  // Cambiar pollRound reinicia la consulta periódica
  const [pollRound, setPollRound] = useState(0)
  const [stalledRound, setStalledRound] = useState<number | null>(null)
  const inProcess = order?.status === 'EnProceso'
  const poll = useEffectEvent(reload)

  // Mientras el servidor descuenta el stock, consulta hasta que cambie el estado, se cumpla el plazo o se salga
  useEffect(() => {
    if (!inProcess) return
    let cancelled = false
    let timer: number
    const deadline = Date.now() + POLL_LIMIT_MS

    function schedule() {
      timer = window.setTimeout(async () => {
        await poll()
        if (cancelled) return
        if (Date.now() >= deadline) setStalledRound(pollRound)
        else schedule()
      }, POLL_MS)
    }
    schedule()

    return () => {
      cancelled = true
      window.clearTimeout(timer)
    }
  }, [inProcess, pollRound])

  if (loading) return <p>Cargando...</p>
  if (!order) {
    return (
      <div className="alert-error" role="alert">
        {error}
      </div>
    )
  }

  const canWrite = hasRole(user?.role, ORDER_WRITERS)
  const { status } = order
  const canConfirm = status === 'Borrador' || status === 'SinStock'
  const canCancel = canConfirm || status === 'Confirmado'
  const hidesPrices = order.items.some((item) => item.unitPrice === null) || order.total === null

  async function act(action: 'confirm' | 'dispatch' | 'cancel') {
    setBusy(true)
    setActionError(null)
    try {
      await apiFetch(`/api/orders/${id}/${action}`, { method: 'POST' })
      setPollRound((round) => round + 1)
    } catch (err) {
      setActionError(errorMessage(err, 'No se pudo completar la acción'))
    }
    // También tras un error: el pedido pudo cambiar desde otra sesión
    await reload()
    setBusy(false)
  }

  function cancelOrder() {
    const warning = status === 'Confirmado' ? ' El stock descontado volverá al inventario.' : ''
    if (window.confirm(`¿Cancelar el pedido #${id}?${warning} No se puede deshacer.`)) {
      act('cancel')
    }
  }

  return (
    <div className="stack">
      <Link to="/pedidos" className="muted">
        ← Volver a pedidos
      </Link>
      <div className="page-head">
        <h1>
          Pedido #{order.id} <StatusBadge status={ORDER_STATUS[status]} />
        </h1>
        {canWrite && (
          <div className="toolbar">
            {canConfirm && (
              <button type="button" className="btn" disabled={busy} onClick={() => act('confirm')}>
                {status === 'SinStock' ? 'Confirmar otra vez' : 'Confirmar'}
              </button>
            )}
            {status === 'Confirmado' && (
              <button
                type="button"
                className="btn"
                disabled={busy}
                onClick={() => {
                  if (window.confirm(`¿Despachar el pedido #${order.id}? No se puede deshacer.`)) act('dispatch')
                }}
              >
                Despachar
              </button>
            )}
            {status === 'Borrador' && (
              <Link to={`/pedidos/${order.id}/editar`} className="btn-secondary">
                Editar
              </Link>
            )}
            {canCancel && (
              <button type="button" className="btn-secondary" disabled={busy} onClick={cancelOrder}>
                Cancelar pedido
              </button>
            )}
          </div>
        )}
      </div>

      {status !== 'Cancelado' && (
        <StepTrack
          steps={status === 'SinStock' ? STEPS.map((step) => (step === 'En proceso' ? 'Sin stock' : step)) : STEPS}
          current={STEP_INDEX[status]}
          label="Avance del pedido"
        />
      )}

      {status === 'SinStock' && (
        <div className="alert-error" role="alert">
          Sin stock: {order.statusReason ?? 'no hay unidades suficientes'}
        </div>
      )}
      {inProcess && (
        <div role="status">
          {stalledRound === pollRound ? (
            <div className="toolbar">
              <span>El pedido sigue en proceso.</span>
              <button
                type="button"
                className="btn-secondary"
                onClick={() => {
                  setPollRound(pollRound + 1)
                  reload()
                }}
              >
                Actualizar
              </button>
              {canWrite && (
                <button type="button" className="btn-secondary" disabled={busy} onClick={() => act('confirm')}>
                  Reintentar
                </button>
              )}
            </div>
          ) : (
            <span className="muted">Descontando stock...</span>
          )}
        </div>
      )}
      {(actionError || error) && (
        <div className="alert-error" role="alert">
          {actionError ?? error}
        </div>
      )}

      <dl className="facts">
        <div>
          <dt>Cliente</dt>
          <dd>{order.customerName}</dd>
        </div>
        {order.customerEmail && (
          <div>
            <dt>Correo</dt>
            <dd>{order.customerEmail}</dd>
          </div>
        )}
        <div>
          <dt>Creado</dt>
          <dd>{formatDateTime(order.createdAt)}</dd>
        </div>
        {order.confirmedAt && (
          <div>
            <dt>Confirmado</dt>
            <dd>{formatDateTime(order.confirmedAt)}</dd>
          </div>
        )}
        {order.dispatchedAt && (
          <div>
            <dt>Despachado</dt>
            <dd>{formatDateTime(order.dispatchedAt)}</dd>
          </div>
        )}
        <div>
          <dt>Total</dt>
          <dd>{formatOptionalMoney(order.total)}</dd>
        </div>
        {order.notes && (
          <div>
            <dt>Notas</dt>
            <dd>{order.notes}</dd>
          </div>
        )}
      </dl>

      {hidesPrices && <p className="muted">Tu rol no ve precios de venta.</p>}
      <div className="table-wrap">
        <table className="table">
          <thead>
            <tr>
              <th>Producto</th>
              <th className="num">Cantidad</th>
              <th className="num">Precio unitario</th>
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
                <td className="num">{formatOptionalMoney(item.unitPrice)}</td>
                <td className="num">{formatOptionalMoney(item.subtotal)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  )
}
