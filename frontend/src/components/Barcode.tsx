import { encodeCode39 } from './code39'

const HEIGHT = 36

// Código de barras real (Code 39): un lector de pistola lo lee y escribe el SKU en el buscador.
export default function Barcode({ value }: { value: string }) {
  const bars = encodeCode39(value)
  if (!bars) return null

  return (
    <svg
      className="barcode"
      viewBox={`0 0 ${bars.width} ${HEIGHT}`}
      width={bars.width}
      height={HEIGHT}
      role="img"
      aria-label={`Código de barras ${value}`}
      shapeRendering="crispEdges"
    >
      {bars.bars.map((bar) => (
        <rect key={bar.x} x={bar.x} y="0" width={bar.width} height={HEIGHT} />
      ))}
    </svg>
  )
}
