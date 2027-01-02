import type { UserRole } from '../api/types'

// Qué ve cada rol. La API es la que manda: esto solo evita mostrar lo que va a rechazar.
export const PRODUCT_ROLES: UserRole[] = ['Admin', 'Inventario', 'Contador']
export const ORDER_ROLES: UserRole[] = ['Admin', 'Inventario', 'Contador']
export const ORDER_WRITERS: UserRole[] = ['Admin', 'Inventario']
export const PURCHASE_WRITERS: UserRole[] = ['Admin', 'Inventario', 'Comprador']

export function hasRole(role: UserRole | undefined, allowed: UserRole[]): boolean {
  return role !== undefined && allowed.includes(role)
}

export function homePath(role: UserRole): string {
  return role === 'Comprador' ? '/compras' : '/productos'
}
