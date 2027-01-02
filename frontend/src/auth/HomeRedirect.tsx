import { Navigate } from 'react-router'
import { useAuth } from './AuthContext'
import { homePath } from './roles'

export default function HomeRedirect() {
  const { user } = useAuth()

  return <Navigate to={user ? homePath(user.role) : '/login'} replace />
}
