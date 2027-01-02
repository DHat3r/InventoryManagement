type StockInfo = {
  stockQuantity: number
  minStockLevel: number
}

/** Cuánto falta para llegar al mínimo y qué parte está cubierta (0 a 100, para la barra). */
export function stockLevel({ stockQuantity, minStockLevel }: StockInfo) {
  const missing = Math.max(0, minStockLevel - stockQuantity)
  const percent = missing === 0 ? 100 : Math.max(0, (stockQuantity / minStockLevel) * 100)
  return { missing, percent }
}
