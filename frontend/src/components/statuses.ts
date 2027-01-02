import type { OrderStatus, PurchaseOrderStatus } from '../api/types'

type StatusInfo = { label: string; className: string }

export const PURCHASE_STATUS: Record<PurchaseOrderStatus, StatusInfo> = {
  Borrador: { label: 'Borrador', className: 'badge' },
  Enviada: { label: 'Enviada', className: 'badge badge-warning' },
  RecibidaParcial: { label: 'Recibida parcial', className: 'badge badge-warning' },
  Recibida: { label: 'Recibida', className: 'badge badge-success' },
  Cancelada: { label: 'Cancelada', className: 'badge badge-danger' },
}

export const ORDER_STATUS: Record<OrderStatus, StatusInfo> = {
  Borrador: { label: 'Borrador', className: 'badge' },
  EnProceso: { label: 'En proceso', className: 'badge badge-warning' },
  Confirmado: { label: 'Confirmado', className: 'badge badge-success' },
  SinStock: { label: 'Sin stock', className: 'badge badge-danger' },
  Despachado: { label: 'Despachado', className: 'badge badge-success' },
  Cancelado: { label: 'Cancelado', className: 'badge badge-danger' },
}
