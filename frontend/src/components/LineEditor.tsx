import { formatMoney, formatOptionalMoney } from '../utils/format'
import { lineSubtotal, linesTotal, type Line } from './lines'

type LineEditorProps = {
  lines: Line[]
  onChange: (lines: Line[]) => void
  // Compras: el costo se escribe. Pedidos: el precio de venta lo fija el sistema.
  mode: 'compra' | 'pedido'
}

// Líneas editables de una orden de compra o de un pedido, con subtotal y total en vivo.
export default function LineEditor({ lines, onChange, mode }: LineEditorProps) {
  const isPurchase = mode === 'compra'
  // Si el rol no ve precios de venta, no se calcula ningún total
  const hidesPrices = !isPurchase && lines.some((line) => line.price === null)

  function update(productId: number, changes: Partial<Line>) {
    onChange(lines.map((line) => (line.productId === productId ? { ...line, ...changes } : line)))
  }

  return (
    <>
      <div className="table-wrap">
        <table className="table">
          <thead>
            <tr>
              <th>Producto</th>
              <th className="num">Cantidad</th>
              <th className="num">{isPurchase ? 'Costo unitario' : 'Precio unitario'}</th>
              <th className="num">Subtotal</th>
              <th>
                <span className="sr-only">Acciones</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {lines.length === 0 && (
              <tr>
                <td colSpan={5} className="muted">
                  Agrega al menos un producto
                </td>
              </tr>
            )}
            {lines.map((line) => (
              <tr key={line.productId}>
                <td>
                  {line.name} <span className="muted">{line.sku}</span>
                </td>
                <td className="num">
                  <input
                    className="input input-num"
                    type="number"
                    min={1}
                    step={1}
                    required
                    aria-label={`Cantidad de ${line.name}`}
                    value={line.quantity}
                    onChange={(event) => update(line.productId, { quantity: event.target.value })}
                  />
                </td>
                <td className="num">
                  {isPurchase ? (
                    <input
                      className="input input-num"
                      type="number"
                      min={0}
                      step={0.01}
                      required
                      aria-label={`Costo unitario de ${line.name}`}
                      value={line.price ?? ''}
                      onChange={(event) => update(line.productId, { price: event.target.value })}
                    />
                  ) : (
                    formatOptionalMoney(line.price === null ? null : Number(line.price))
                  )}
                </td>
                <td className="num">{formatOptionalMoney(lineSubtotal(line))}</td>
                <td>
                  <button
                    type="button"
                    className="btn-secondary"
                    aria-label={`Quitar ${line.name}`}
                    onClick={() => onChange(lines.filter((other) => other.productId !== line.productId))}
                  >
                    Quitar
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {lines.length === 0 ? null : hidesPrices ? (
        <p className="muted">Tu rol no ve precios de venta.</p>
      ) : (
        <p>
          <strong>Total: {formatMoney(linesTotal(lines))}</strong>
        </p>
      )}
    </>
  )
}
