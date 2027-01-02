import { useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { apiFetch } from '../api/client'
import type { PagedResult, Product, ProductListItem, PurchaseOrder, Supplier } from '../api/types'
import { useAuth } from '../auth/AuthContext'
import { hasRole, PRODUCT_ROLES } from '../auth/roles'
import LineEditor from '../components/LineEditor'
import type { Line } from '../components/lines'
import ProductPicker from '../components/ProductPicker'
import { errorMessage } from '../utils/errors'
import { useResource } from '../utils/useResource'

const MAX_LINES = 100 // límite de la API
// Cada producto con stock bajo necesita su detalle (costo y mínimo) y la API limita las peticiones por minuto
const MAX_LOW_STOCK_PER_CLICK = 40

// Crea una orden (sin id en la ruta) o edita un borrador (con id).
export default function PurchaseOrderFormPage() {
  const { id } = useParams()
  const suppliers = useResource<PagedResult<Supplier>>('/api/suppliers?isActive=true&pageSize=100')
  const order = useResource<PurchaseOrder>(id ? `/api/purchase-orders/${id}` : null)
  const error = suppliers.error ?? order.error

  if (error) {
    return (
      <div className="alert-error" role="alert">
        {error}
      </div>
    )
  }
  if (suppliers.loading || order.loading || !suppliers.data) {
    return <p>Cargando...</p>
  }
  if (order.data && order.data.status !== 'Borrador') {
    return (
      <>
        <div className="alert-error">Solo se pueden editar órdenes en borrador.</div>
        <Link to={`/compras/${order.data.id}`}>Volver a la orden</Link>
      </>
    )
  }
  return <PurchaseOrderForm order={order.data} suppliers={suppliers.data.data} />
}

function PurchaseOrderForm({ order, suppliers }: { order: PurchaseOrder | null; suppliers: Supplier[] }) {
  const navigate = useNavigate()
  const { user } = useAuth()
  // La API no deja a Comprador consultar productos: puede ajustar líneas, pero no agregarlas
  const canReadProducts = hasRole(user?.role, PRODUCT_ROLES)
  const [supplierId, setSupplierId] = useState(() =>
    order && suppliers.some((supplier) => supplier.id === order.supplierId) ? String(order.supplierId) : '',
  )
  const [notes, setNotes] = useState(order?.notes ?? '')
  const [lines, setLines] = useState<Line[]>(
    () =>
      order?.items.map((item) => ({
        productId: item.productId,
        name: item.productName,
        sku: item.productSKU,
        quantity: String(item.quantity),
        price: String(item.unitCost),
      })) ?? [],
  )
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)

  function addLines(added: Line[]) {
    setLines((current) =>
      [...current, ...added.filter((line) => current.every((other) => other.productId !== line.productId))].slice(
        0,
        MAX_LINES,
      ),
    )
  }

  // Detalle del producto: de ahí sale el costo actual que se propone
  async function toLine(productId: number, quantity?: number): Promise<Line> {
    const product = await apiFetch<Product>(`/api/products/${productId}`)
    return {
      productId,
      name: product.name,
      sku: product.sku,
      quantity: String(quantity ?? Math.max(product.minStockLevel * 2 - product.stockQuantity, 1)),
      price: String(product.cost),
    }
  }

  async function handleSelect(product: ProductListItem) {
    setError(null)
    try {
      addLines([await toLine(product.id, 1)])
    } catch (err) {
      setError(errorMessage(err, 'No se pudo cargar el producto'))
    }
  }

  async function addLowStock() {
    setBusy(true)
    setError(null)
    setNotice(null)
    try {
      const lowStock = await apiFetch<ProductListItem[]>('/api/products/low-stock')
      const missing = lowStock.filter((product) => lines.every((line) => line.productId !== product.id))
      const batch = missing.slice(0, Math.min(MAX_LOW_STOCK_PER_CLICK, MAX_LINES - lines.length))
      const results = await Promise.allSettled(batch.map((product) => toLine(product.id)))
      const added = results.flatMap((result) => (result.status === 'fulfilled' ? [result.value] : []))
      addLines(added)

      const failed = results.find((result) => result.status === 'rejected')
      if (failed) setError(errorMessage(failed.reason, 'No se pudieron cargar algunos productos'))
      const left = missing.length - added.length
      setNotice(
        missing.length === 0
          ? 'No hay más productos con stock bajo por agregar'
          : `Se agregaron ${added.length} productos` + (left > 0 ? `; quedan ${left} sin agregar` : ''),
      )
    } catch (err) {
      setError(errorMessage(err, 'No se pudo consultar el stock bajo'))
    } finally {
      setBusy(false)
    }
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (lines.length === 0) {
      setError('La orden debe tener al menos un ítem')
      return
    }
    setBusy(true)
    setError(null)
    try {
      const saved = await apiFetch<PurchaseOrder>(order ? `/api/purchase-orders/${order.id}` : '/api/purchase-orders', {
        method: order ? 'PUT' : 'POST',
        body: {
          supplierId: Number(supplierId),
          notes: notes.trim() || null,
          items: lines.map((line) => ({
            productId: line.productId,
            quantity: Number(line.quantity),
            unitCost: Number(line.price),
          })),
        },
      })
      navigate(`/compras/${saved.id}`)
    } catch (err) {
      setError(errorMessage(err, 'No se pudo guardar la orden'))
      setBusy(false)
    }
  }

  const backTo = order ? `/compras/${order.id}` : '/compras'

  return (
    <>
      <Link to={backTo} className="muted">
        ← Volver
      </Link>
      <h1>{order ? `Editar OC-${order.id}` : 'Nueva orden de compra'}</h1>

      <form className="card stack" onSubmit={handleSubmit}>
        <div className="field">
          <label htmlFor="purchase-supplier">Proveedor</label>
          <select
            id="purchase-supplier"
            className="select"
            required
            value={supplierId}
            onChange={(event) => setSupplierId(event.target.value)}
          >
            <option value="">Selecciona un proveedor activo</option>
            {suppliers.map((supplier) => (
              <option key={supplier.id} value={supplier.id}>
                {supplier.name}
              </option>
            ))}
          </select>
        </div>

        {canReadProducts ? (
          <>
            <ProductPicker
              onSelect={handleSelect}
              isExcluded={(product) =>
                product.lifecycle === 'Descontinuado' || lines.some((line) => line.productId === product.id)
              }
            />
            <div>
              <button type="button" className="btn-secondary" disabled={busy} onClick={addLowStock}>
                Agregar productos con stock bajo
              </button>
            </div>
          </>
        ) : (
          <div className="alert-error">
            Tu rol no puede consultar el catálogo de productos, así que no puedes agregar líneas a una orden. Pide a
            Admin o a Inventario que la cree; en un borrador puedes cambiar proveedor, cantidades, costos y notas.
          </div>
        )}

        {notice && (
          <p className="muted" role="status">
            {notice}
          </p>
        )}
        <div>
          <LineEditor lines={lines} onChange={setLines} mode="compra" />
        </div>

        <div className="field">
          <label htmlFor="purchase-notes">Notas</label>
          <textarea
            id="purchase-notes"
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
            {busy ? 'Espera...' : 'Guardar borrador'}
          </button>
          <Link to={backTo} className="btn-secondary">
            Cancelar
          </Link>
        </div>
      </form>
    </>
  )
}
