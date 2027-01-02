import { NavLink, Outlet } from 'react-router'
import type { UserRole } from '../api/types'
import { useAuth } from '../auth/AuthContext'
import { hasRole, ORDER_ROLES, PRODUCT_ROLES } from '../auth/roles'
import BrandMark from './BrandMark'

// La API también restringe cada sección; ocultar el enlace solo evita mostrar algo inútil
const links: { to: string; label: string; roles: UserRole[] }[] = [
  { to: '/productos', label: 'Productos', roles: PRODUCT_ROLES },
  { to: '/pedidos', label: 'Pedidos', roles: ORDER_ROLES },
  { to: '/compras', label: 'Compras', roles: ['Admin', 'Inventario', 'Contador', 'Comprador'] },
  { to: '/proveedores', label: 'Proveedores', roles: ['Admin', 'Inventario', 'Contador', 'Comprador'] },
  { to: '/aprobaciones', label: 'Aprobaciones', roles: ['Admin'] },
]

export default function Layout() {
  const { user, logout } = useAuth()

  return (
    <>
      <header className="header">
        <div className="header-left">
          <span className="brand">
            <BrandMark />
            InventoryManagement
          </span>
          <nav className="nav" aria-label="Secciones">
            {links
              .filter((link) => hasRole(user?.role, link.roles))
              .map((link) => (
                <NavLink key={link.to} to={link.to} className="nav-link">
                  {link.label}
                </NavLink>
              ))}
          </nav>
        </div>

        <div className="header-right">
          {user && (
            <span className="user">
              {user.fullName}
              <small>{user.role}</small>
            </span>
          )}
          <button type="button" className="btn-secondary" onClick={() => logout()}>
            Cerrar sesión
          </button>
        </div>
      </header>

      <main className="container">
        <Outlet />
      </main>
    </>
  )
}
