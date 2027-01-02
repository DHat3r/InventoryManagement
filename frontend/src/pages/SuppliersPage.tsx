import { useState, type FormEvent } from 'react'
import { apiFetch } from '../api/client'
import type { PagedResult, Supplier } from '../api/types'
import { useAuth } from '../auth/AuthContext'
import { hasRole, PURCHASE_WRITERS } from '../auth/roles'
import Pagination from '../components/Pagination'
import { errorMessage } from '../utils/errors'
import { formatRut } from '../utils/format'
import { useDebounced } from '../utils/useDebounced'
import { useResource } from '../utils/useResource'

const PAGE_SIZE = 20

export default function SuppliersPage() {
  const { user } = useAuth()
  const canWrite = hasRole(user?.role, PURCHASE_WRITERS)
  const isAdmin = user?.role === 'Admin'
  const [searchText, setSearchText] = useState('')
  const [activeFilter, setActiveFilter] = useState('true')
  const [page, setPage] = useState(1)
  // null: formulario cerrado; 'nuevo': crear; un proveedor: editar
  const [editing, setEditing] = useState<Supplier | 'nuevo' | null>(null)
  const [busyId, setBusyId] = useState<number | null>(null)
  const [actionError, setActionError] = useState<string | null>(null)
  const [success, setSuccess] = useState<string | null>(null)
  const search = useDebounced(searchText.trim())

  const params = new URLSearchParams({ page: String(page), pageSize: String(PAGE_SIZE) })
  if (search) params.set('search', search)
  if (activeFilter) params.set('isActive', activeFilter)
  const { data, loading, error, reload } = useResource<PagedResult<Supplier>>(`/api/suppliers?${params}`)
  const suppliers = data?.data ?? []

  async function toggleActive(supplier: Supplier) {
    if (supplier.isActive && !window.confirm(`¿Desactivar a ${supplier.name}? No se podrá usar en órdenes nuevas.`)) {
      return
    }
    setBusyId(supplier.id)
    setActionError(null)
    setSuccess(null)
    try {
      await apiFetch(`/api/suppliers/${supplier.id}${supplier.isActive ? '' : '/reactivate'}`, {
        method: supplier.isActive ? 'DELETE' : 'POST',
      })
      await reload()
      setSuccess(supplier.isActive ? 'Proveedor desactivado' : 'Proveedor reactivado')
    } catch (err) {
      setActionError(errorMessage(err, 'No se pudo cambiar el estado del proveedor'))
    } finally {
      setBusyId(null)
    }
  }

  return (
    <>
      <div className="page-head">
        <h1>Proveedores</h1>
        {canWrite && editing === null && (
          <button
            type="button"
            className="btn"
            onClick={() => {
              setEditing('nuevo')
              setSuccess(null)
            }}
          >
            Nuevo proveedor
          </button>
        )}
      </div>

      {editing !== null && (
        <SupplierForm
          key={editing === 'nuevo' ? 'nuevo' : editing.id}
          supplier={editing === 'nuevo' ? null : editing}
          onClose={() => setEditing(null)}
          onSaved={async (message) => {
            setEditing(null)
            setSuccess(message)
            await reload()
          }}
        />
      )}

      <div className="toolbar">
        <input
          className="input"
          type="search"
          aria-label="Buscar proveedor"
          placeholder="Buscar por nombre o RUT"
          value={searchText}
          onChange={(event) => {
            setSearchText(event.target.value)
            setPage(1)
          }}
        />
        <select
          className="select"
          aria-label="Filtrar por estado"
          value={activeFilter}
          onChange={(event) => {
            setActiveFilter(event.target.value)
            setPage(1)
          }}
        >
          <option value="true">Activos</option>
          <option value="false">Inactivos</option>
          <option value="">Todos</option>
        </select>
      </div>

      {(error || actionError) && (
        <div className="alert-error" role="alert">
          {actionError ?? error}
        </div>
      )}
      {success && (
        <div className="alert-success" role="status">
          {success}
        </div>
      )}

      <div className="table-wrap">
        <table className="table">
          <thead>
            <tr>
              <th>Nombre</th>
              <th>RUT</th>
              <th>Contacto</th>
              <th>Dirección</th>
              <th>Estado</th>
              {canWrite && <th>Acciones</th>}
            </tr>
          </thead>
          <tbody>
            {(loading || (!error && suppliers.length === 0)) && (
              <tr>
                <td colSpan={canWrite ? 6 : 5} className="muted">
                  {loading ? 'Cargando...' : 'No hay proveedores que coincidan'}
                </td>
              </tr>
            )}
            {suppliers.map((supplier) => (
              <tr key={supplier.id}>
                <td>{supplier.name}</td>
                <td style={{ whiteSpace: 'nowrap' }}>{formatRut(supplier.rut)}</td>
                <td>{[supplier.email, supplier.phone].filter(Boolean).join(' · ') || '—'}</td>
                <td>{supplier.address || '—'}</td>
                <td>
                  <span className={supplier.isActive ? 'badge badge-success' : 'badge badge-danger'}>
                    {supplier.isActive ? 'Activo' : 'Inactivo'}
                  </span>
                </td>
                {canWrite && (
                  <td style={{ whiteSpace: 'nowrap' }}>
                    <button
                      type="button"
                      className="btn-secondary"
                      onClick={() => {
                        setEditing(supplier)
                        setSuccess(null)
                        window.scrollTo({ top: 0 })
                      }}
                    >
                      Editar
                    </button>
                    {isAdmin && (
                      <>
                        {' '}
                        <button
                          type="button"
                          className="btn-secondary"
                          disabled={busyId === supplier.id}
                          onClick={() => toggleActive(supplier)}
                        >
                          {supplier.isActive ? 'Desactivar' : 'Reactivar'}
                        </button>
                      </>
                    )}
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {data && <Pagination result={data} onChange={setPage} />}
    </>
  )
}

const FIELDS = [
  { key: 'name', label: 'Nombre', type: 'text', maxLength: 200, required: true },
  { key: 'rut', label: 'RUT', type: 'text', maxLength: 20, required: true },
  { key: 'email', label: 'Correo', type: 'email', maxLength: 254, required: false },
  { key: 'phone', label: 'Teléfono', type: 'tel', maxLength: 30, required: false },
  { key: 'address', label: 'Dirección', type: 'text', maxLength: 300, required: false },
] as const

function SupplierForm({
  supplier,
  onClose,
  onSaved,
}: {
  supplier: Supplier | null
  onClose: () => void
  onSaved: (message: string) => void
}) {
  const [form, setForm] = useState({
    name: supplier?.name ?? '',
    rut: supplier ? formatRut(supplier.rut) : '',
    email: supplier?.email ?? '',
    phone: supplier?.phone ?? '',
    address: supplier?.address ?? '',
  })
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setSaving(true)
    setError(null)
    try {
      await apiFetch(supplier ? `/api/suppliers/${supplier.id}` : '/api/suppliers', {
        method: supplier ? 'PUT' : 'POST',
        body: {
          name: form.name.trim(),
          rut: form.rut.trim(),
          email: form.email.trim() || null,
          phone: form.phone.trim() || null,
          address: form.address.trim() || null,
        },
      })
      onSaved(supplier ? 'Proveedor actualizado' : 'Proveedor creado')
    } catch (err) {
      setError(errorMessage(err, 'No se pudo guardar el proveedor'))
      setSaving(false)
    }
  }

  return (
    <form className="card" style={{ marginBottom: 16 }} onSubmit={handleSubmit}>
      <h2>{supplier ? `Editar ${supplier.name}` : 'Nuevo proveedor'}</h2>
      <div className="form-grid">
        {FIELDS.map((field, index) => (
          <div className="field" key={field.key}>
            <label htmlFor={`supplier-${field.key}`}>{field.label}</label>
            <input
              id={`supplier-${field.key}`}
              className="input"
              type={field.type}
              maxLength={field.maxLength}
              required={field.required}
              autoFocus={index === 0}
              value={form[field.key]}
              onChange={(event) => setForm({ ...form, [field.key]: event.target.value })}
            />
          </div>
        ))}
      </div>
      {error && (
        <div className="alert-error" role="alert">
          {error}
        </div>
      )}
      <div className="toolbar">
        <button type="submit" className="btn" disabled={saving}>
          {saving ? 'Guardando...' : 'Guardar'}
        </button>
        <button type="button" className="btn-secondary" disabled={saving} onClick={onClose}>
          Cancelar
        </button>
      </div>
    </form>
  )
}
