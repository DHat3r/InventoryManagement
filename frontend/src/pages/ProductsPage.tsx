import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { ApiError, apiFetch } from '../api/client'
import type { PagedResult, ProductListItem } from '../api/types'
import { useAuth } from '../auth/AuthContext'
import Barcode from '../components/Barcode'
import Pagination from '../components/Pagination'
import ProductStatusBadge from '../components/ProductStatusBadge'
import { formatMoney } from '../utils/format'
import { stockLevel } from '../utils/stock'

const PAGE_SIZE = 20
const SEARCH_DEBOUNCE_MS = 300

export default function ProductsPage() {
  const { user } = useAuth()
  // El precio de venta es información comercial: Inventario no lo ve (evita fugas y confusiones con el costo)
  const canSeeSalePrice = user?.role === 'Admin' || user?.role === 'Contador'
  const canEditCatalog = user?.role === 'Admin' || user?.role === 'Inventario'
  const [searchText, setSearchText] = useState('')
  const [search, setSearch] = useState('')
  const [lowStockOnly, setLowStockOnly] = useState(false)
  const [outOfStockOnly, setOutOfStockOnly] = useState(false)
  const [page, setPage] = useState(1)
  const [result, setResult] = useState<PagedResult<ProductListItem> | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)

  // Espera a que el usuario deje de escribir antes de consultar al servidor.
  useEffect(() => {
    const timer = setTimeout(() => {
      setSearch(searchText.trim())
      setPage(1)
    }, SEARCH_DEBOUNCE_MS)
    return () => clearTimeout(timer)
  }, [searchText])

  useEffect(() => {
    // Si el usuario cambia los filtros antes de que llegue la respuesta, ignoramos la vieja.
    let cancelled = false
    setLoading(true)
    setError(null)

    apiFetch<PagedResult<ProductListItem>>(buildUrl(page, search, lowStockOnly, outOfStockOnly))
      .then((data) => {
        if (!cancelled) setResult(data)
      })
      .catch((err: unknown) => {
        if (!cancelled) {
          setResult(null)
          setError(errorMessage(err))
        }
      })
      .finally(() => {
        if (!cancelled) setLoading(false)
      })

    return () => {
      cancelled = true
    }
  }, [page, search, lowStockOnly, outOfStockOnly])

  const products = result?.data ?? []

  return (
    <>
      <div className="page-head">
        <h1>Productos</h1>
        {canEditCatalog && (
          <Link to="/productos/nuevo" className="btn">
            Nuevo producto
          </Link>
        )}
      </div>

      <div className="toolbar">
        <input
          className="input"
          type="search"
          aria-label="Buscar producto"
          placeholder="Buscar por nombre o SKU, o escanear la etiqueta"
          value={searchText}
          onChange={(e) => setSearchText(e.target.value)}
        />
        <label>
          <input
            type="checkbox"
            checked={lowStockOnly}
            onChange={(e) => {
              setLowStockOnly(e.target.checked)
              setPage(1)
            }}
          />{' '}
          Solo stock bajo
        </label>
        <label>
          <input
            type="checkbox"
            checked={outOfStockOnly}
            onChange={(e) => {
              setOutOfStockOnly(e.target.checked)
              setPage(1)
            }}
          />{' '}
          Solo sin stock
        </label>
        <span className="muted">{result ? `${result.totalCount} productos` : ''}</span>
      </div>

      {error && <div className="alert-error">{error}</div>}

      {loading && <p className="muted">Cargando...</p>}
      {!loading && !error && products.length === 0 && <p>No hay productos que coincidan</p>}
      {!loading && products.length > 0 && (
        <ul className="tags">
          {products.map((product) => (
            <ProductTag
              key={product.id}
              product={product}
              canSeeSalePrice={canSeeSalePrice}
              canEditCatalog={canEditCatalog}
            />
          ))}
        </ul>
      )}

      {result && <Pagination result={result} onChange={setPage} />}
    </>
  )
}

// Etiqueta colgante: el color de la etiqueta completa dice si hay que reponer.
function ProductTag({
  product,
  canSeeSalePrice,
  canEditCatalog,
}: {
  product: ProductListItem
  canSeeSalePrice: boolean
  canEditCatalog: boolean
}) {
  // Un producto retirado o descontinuado no se repone: no se marca ni se dice cuánto falta.
  const tracked = product.lifecycle === 'Activo'
  const level = !tracked ? '' : product.isOutOfStock ? 'tag-empty' : product.isLowStock ? 'tag-low' : ''
  return (
    <li className={`tag ${level}`}>
      <p className="tag-category">{product.category.name}</p>
      <h2>{product.name}</h2>
      <StockGauge product={product} tracked={tracked} />
      <div>
        <ProductStatusBadge product={product} />
      </div>
      {product.sku && (
        <div className="tag-code">
          <Barcode value={product.sku} />
          <span>{product.sku}</span>
        </div>
      )}
      {canSeeSalePrice && (
        <p className="tag-price">
          {product.price === null ? 'Sin precio de venta' : `Precio de venta: ${formatMoney(product.price)}`}
        </p>
      )}
      <div className="tag-actions">
        <Link to={`/productos/${product.id}/kardex`} aria-label={`Ver kardex de ${product.name}`}>
          Ver kardex
        </Link>
        {canEditCatalog && (
          <Link to={`/productos/${product.id}/editar`} aria-label={`Editar ${product.name}`}>
            Editar
          </Link>
        )}
      </div>
    </li>
  )
}

function StockGauge({ product, tracked }: { product: ProductListItem; tracked: boolean }) {
  const { missing, percent } = stockLevel(product)
  const stock = product.stockQuantity.toLocaleString('es-CL')
  const min = product.minStockLevel.toLocaleString('es-CL')

  if (!tracked) {
    return (
      <p className="tag-stock">
        <strong>{stock}</strong> en stock
      </p>
    )
  }
  return (
    <div>
      <p className="tag-stock">
        <strong>{stock}</strong> {missing > 0 ? `de ${min}` : 'en stock'}
      </p>
      <div className="tag-gauge" aria-hidden="true">
        <span style={{ width: `${percent}%` }} />
      </div>
      <p className="tag-missing">
        {missing > 0 ? (
          <strong>{missing === 1 ? 'Falta 1' : `Faltan ${missing.toLocaleString('es-CL')}`}</strong>
        ) : (
          `Mínimo ${min}`
        )}
      </p>
    </div>
  )
}

function buildUrl(page: number, search: string, lowStockOnly: boolean, outOfStockOnly: boolean): string {
  let url = `/api/products?page=${page}&pageSize=${PAGE_SIZE}&sortBy=shortage:desc,name`
  if (search) {
    url += `&search=${encodeURIComponent(search)}`
  }
  if (lowStockOnly) {
    url += '&lowStockOnly=true'
  }
  if (outOfStockOnly) {
    url += '&outOfStockOnly=true'
  }
  return url
}

function errorMessage(err: unknown): string {
  return err instanceof ApiError ? err.message : 'No se pudieron cargar los productos'
}
