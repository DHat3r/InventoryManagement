// Línea en edición. Los números se guardan como texto, igual que en los campos.
export type Line = {
  productId: number
  name: string
  sku: string | null
  quantity: string
  price: string | null // costo (compra) o precio de venta (pedido); null si el rol no lo ve
}

export function lineSubtotal(line: Line): number | null {
  return line.price === null ? null : Number(line.quantity) * Number(line.price)
}

export function linesTotal(lines: Line[]): number {
  return lines.reduce((total, line) => total + (lineSubtotal(line) ?? 0), 0)
}
