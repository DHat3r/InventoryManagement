import { Navigate, Outlet } from 'react-router'
import type { UserRole } from '../api/types'
import { useAuth } from './AuthContext'
import { hasRole } from './roles'

export default function RequireRole({ roles }: { roles: UserRole[] }) {
  const { user } = useAuth()

  if (!hasRole(user?.role, roles)) {
    return <Navigate to="/" replace />
  }
  return <Outlet />
}
