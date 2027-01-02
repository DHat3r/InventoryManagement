const moneyFormat = new Intl.NumberFormat('es-CL', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
const dateTimeFormat = new Intl.DateTimeFormat('es-CL', { dateStyle: 'short', timeStyle: 'short' })

export function formatMoney(value: number): string {
  return `$ ${moneyFormat.format(value)}`
}

export function formatDateTime(isoDate: string): string {
  return dateTimeFormat.format(new Date(isoDate))
}

// Acepta el RUT con o sin puntos y guion: 123456785 -> 12.345.678-5
export function formatRut(rut: string): string {
  const clean = rut.replace(/[^0-9kK]/g, '').toUpperCase()
  if (clean.length < 2) {
    return rut
  }
  const body = clean.slice(0, -1).replace(/\B(?=(\d{3})+(?!\d))/g, '.')
  return `${body}-${clean.slice(-1)}`
}

export function formatOptionalMoney(value: number | null): string {
  return value === null ? '—' : formatMoney(value)
}
