import { useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { apiFetch } from '../api/client'
import type { Order, ProductListItem } from '../api/types'
import { useAuth } from '../auth/AuthContext'
import LineEditor from '../components/LineEditor'
import type { Line } from '../components/lines'
import ProductPicker from '../components/ProductPicker'
import { errorMessage } from '../utils/errors'
import { useResource } from '../utils/useResource'

// Crea un pedido (sin id en la ruta) o edita un borrador (con id).
export default function OrderFormPage() {
  const { id } = useParams()
  const { data: order, error, loading } = useResource<Order>(id ? `/api/orders/${id}` : null)

  if (error) {
    return (
      <div className="alert-error" role="alert">
        {error}
      </div>
    )
  }
  if (loading) return <p>Cargando...</p>
  if (order && order.status !== 'Borrador') {
    return (
      <>
        <div className="alert-error">Solo se pueden editar pedidos en borrador.</div>
        <Link to={`/pedidos/${order.id}`}>Volver al pedido</Link>
      </>
    )
  }
  return <OrderForm order={order} />
}

function OrderForm({ order }: { order: Order | null }) {
  const navigate = useNavigate()
  const { user } = useAuth()
  const [customerName, setCustomerName] = useState(order?.customerName ?? '')
  const [customerEmail, setCustomerEmail] = useState(order?.customerEmail ?? '')
  const [notes, setNotes] = useState(order?.notes ?? '')
  const [lines, setLines] = useState<Line[]>(
    () =>
      order?.items.map((item) => ({
        productId: item.productId,
        name: item.productName,
        sku: item.productSKU,
        quantity: String(item.quantity),
        price: item.unitPrice === null ? null : String(item.unitPrice),
      })) ?? [],
  )
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  function addProduct(product: ProductListItem) {
    setLines((current) => [
      ...current,
      {
        productId: product.id,
        name: product.name,
        sku: product.sku,
        quantity: '1',
        price: product.price === null ? null : String(product.price),
      },
    ])
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (lines.length === 0) {
      setError('El pedido debe tener al menos un ítem')
      return
    }
    setBusy(true)
    setError(null)
    try {
      const saved = await apiFetch<Order>(order ? `/api/orders/${order.id}` : '/api/orders', {
        method: order ? 'PUT' : 'POST',
        body: {
          customerName: customerName.trim(),
          customerEmail: customerEmail.trim() || null,
          notes: notes.trim() || null,
          items: lines.map((line) => ({ productId: line.productId, quantity: Number(line.quantity) })),
        },
      })
      navigate(`/pedidos/${saved.id}`)
    } catch (err) {
      setError(errorMessage(err, 'No se pudo guardar el pedido'))
      setBusy(false)
    }
  }

  const backTo = order ? `/pedidos/${order.id}` : '/pedidos'

  return (
    <>
      <Link to={backTo} className="muted">
        ← Volver
      </Link>
      <h1>{order ? `Editar pedido #${order.id}` : 'Nuevo pedido'}</h1>

      <form className="card stack" onSubmit={handleSubmit}>
        <div className="form-grid">
          <div className="field">
            <label htmlFor="order-customer">Cliente</label>
            <input
              id="order-customer"
              className="input"
              required
              maxLength={200}
              value={customerName}
              onChange={(event) => setCustomerName(event.target.value)}
            />
          </div>
          <div className="field">
            <label htmlFor="order-email">Correo (opcional)</label>
            <input
              id="order-email"
              className="input"
              type="email"
              maxLength={254}
              value={customerEmail}
              onChange={(event) => setCustomerEmail(event.target.value)}
            />
          </div>
        </div>

        {/* Inventario no ve precios de venta: el LineEditor muestra "—" y no calcula totales */}
        <ProductPicker
          onSelect={addProduct}
          isExcluded={(product) =>
            product.approvalStatus !== 'Aprobado' ||
            product.lifecycle === 'Retirado' ||
            product.isPossiblyUnavailable ||
            lines.some((line) => line.productId === product.id)
          }
        />
        <div>
          <LineEditor lines={lines} onChange={setLines} mode="pedido" />
          {user?.role === 'Inventario' && lines.length === 0 && <p className="muted">Tu rol no ve precios de venta.</p>}
        </div>

        <div className="field">
          <label htmlFor="order-notes">Notas</label>
          <textarea
            id="order-notes"
            className="input"
            maxLength={500}
            value={notes}
            onChange={(event) => setNotes(event.target.value)}
          />
        </div>

        {error && (
          <div className="alert-error" role="alert">
            {error}
          </div>
        )}
        <div className="toolbar">
          <button type="submit" className="btn" disabled={busy}>
            {busy ? 'Guardando...' : 'Guardar borrador'}
          </button>
          <Link to={backTo} className="btn-secondary">
            Cancelar
          </Link>
        </div>
      </form>
    </>
  )
}
