// Insignia de estado de compras y pedidos: siempre con texto, nunca solo color.
export default function StatusBadge({ status }: { status: { label: string; className: string } }) {
  return <span className={status.className}>{status.label}</span>
}
