import { Route, Routes } from 'react-router'
import HomeRedirect from './auth/HomeRedirect'
import RequireAuth from './auth/RequireAuth'
import RequireRole from './auth/RequireRole'
import { ORDER_ROLES, ORDER_WRITERS, PRODUCT_ROLES, PURCHASE_WRITERS } from './auth/roles'
import Layout from './components/Layout'
import ApprovalsPage from './pages/ApprovalsPage'
import KardexPage from './pages/KardexPage'
import LoginPage from './pages/LoginPage'
import OrderDetailPage from './pages/OrderDetailPage'
import OrderFormPage from './pages/OrderFormPage'
import OrdersPage from './pages/OrdersPage'
import ProductFormPage from './pages/ProductFormPage'
import ProductsPage from './pages/ProductsPage'
import PurchaseOrderDetailPage from './pages/PurchaseOrderDetailPage'
import PurchaseOrderFormPage from './pages/PurchaseOrderFormPage'
import PurchaseOrdersPage from './pages/PurchaseOrdersPage'
import SuppliersPage from './pages/SuppliersPage'

export default function App() {
  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />

      <Route element={<RequireAuth />}>
        <Route element={<Layout />}>
          <Route element={<RequireRole roles={PRODUCT_ROLES} />}>
            <Route path="/productos" element={<ProductsPage />} />
            <Route path="/productos/nuevo" element={<ProductFormPage />} />
            <Route path="/productos/:id/editar" element={<ProductFormPage />} />
            <Route path="/productos/:id/kardex" element={<KardexPage />} />
          </Route>
          <Route path="/aprobaciones" element={<ApprovalsPage />} />

          <Route path="/proveedores" element={<SuppliersPage />} />
          <Route path="/compras" element={<PurchaseOrdersPage />} />
          <Route path="/compras/:id" element={<PurchaseOrderDetailPage />} />
          <Route element={<RequireRole roles={PURCHASE_WRITERS} />}>
            <Route path="/compras/nueva" element={<PurchaseOrderFormPage key="nueva" />} />
            <Route path="/compras/:id/editar" element={<PurchaseOrderFormPage key="editar" />} />
          </Route>

          <Route element={<RequireRole roles={ORDER_ROLES} />}>
            <Route path="/pedidos" element={<OrdersPage />} />
            <Route path="/pedidos/:id" element={<OrderDetailPage />} />
          </Route>
          <Route element={<RequireRole roles={ORDER_WRITERS} />}>
            <Route path="/pedidos/nuevo" element={<OrderFormPage key="nuevo" />} />
            <Route path="/pedidos/:id/editar" element={<OrderFormPage key="editar" />} />
          </Route>
        </Route>
      </Route>

      <Route path="*" element={<HomeRedirect />} />
    </Routes>
  )
}
