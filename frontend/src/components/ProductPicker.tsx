import { useId, useState, type KeyboardEvent } from 'react'
import type { PagedResult, ProductListItem } from '../api/types'
import { useDebounced } from '../utils/useDebounced'
import { useResource } from '../utils/useResource'

type ProductPickerProps = {
  onSelect: (product: ProductListItem) => void
  // Productos que no se ofrecen: ya agregados o que no aplican a esta pantalla
  isExcluded: (product: ProductListItem) => boolean
}

// Combobox con búsqueda en el servidor: trae pocas coincidencias, nunca el catálogo completo.
export default function ProductPicker({ onSelect, isExcluded }: ProductPickerProps) {
  const id = useId()
  const listId = `${id}-lista`
  const [text, setText] = useState('')
  const [open, setOpen] = useState(false)
  const [active, setActive] = useState(0)
  const search = useDebounced(text.trim())
  const { data, loading, error } = useResource<PagedResult<ProductListItem>>(
    search ? `/api/products?search=${encodeURIComponent(search)}&pageSize=20&sortBy=name` : null,
  )

  const options = (data?.data ?? []).filter((product) => !isExcluded(product))
  const activeIndex = Math.min(active, Math.max(options.length - 1, 0))
  const showList = open && options.length > 0

  function select(product: ProductListItem) {
    onSelect(product)
    setText('')
    setOpen(false)
    setActive(0)
  }

  function handleKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault()
      setOpen(true)
      const step = event.key === 'ArrowDown' ? 1 : -1
      setActive((activeIndex + step + options.length) % Math.max(options.length, 1))
    } else if (event.key === 'Enter') {
      // Enter elige la opción: nunca envía el formulario que contiene al buscador
      event.preventDefault()
      if (showList) select(options[activeIndex])
    } else if (event.key === 'Escape') {
      setOpen(false)
    }
  }

  let status = ''
  if (open && search) {
    if (error) status = error
    else if (loading) status = 'Buscando...'
    else if (options.length === 0) status = 'No hay productos disponibles que coincidan'
    else status = `${options.length} resultados; usa las flechas y Enter`
  }

  return (
    <div className="field picker">
      <label htmlFor={id}>Agregar producto</label>
      <input
        id={id}
        className="input"
        role="combobox"
        aria-expanded={showList}
        aria-controls={listId}
        aria-autocomplete="list"
        aria-activedescendant={showList ? `${id}-${options[activeIndex].id}` : undefined}
        autoComplete="off"
        placeholder="Buscar por nombre o SKU"
        value={text}
        onChange={(event) => {
          setText(event.target.value)
          setOpen(true)
          setActive(0)
        }}
        onKeyDown={handleKeyDown}
        onBlur={() => setOpen(false)}
      />
      <ul id={listId} role="listbox" aria-label="Productos" hidden={!showList}>
        {options.map((product, index) => (
          <li
            key={product.id}
            id={`${id}-${product.id}`}
            role="option"
            aria-selected={index === activeIndex}
            // Evita que el campo pierda el foco antes de registrar el clic
            onMouseDown={(event) => event.preventDefault()}
            onClick={() => select(product)}
          >
            {product.name} <span className="muted">{product.sku} · stock {product.stockQuantity}</span>
          </li>
        ))}
      </ul>
      <span className="muted" aria-live="polite">
        {status}
      </span>
    </div>
  )
}
