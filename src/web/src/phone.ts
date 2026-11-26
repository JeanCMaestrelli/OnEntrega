export function phoneDigits(value: string): string { return value.replace(/\D/g, '').slice(0, 11) }
export function formatPhone(value: string | null | undefined): string {
  const digits = phoneDigits(value ?? '')
  if (!digits) return ''
  if (digits.length <= 2) return `(${digits}`
  if (digits.length <= 7) return `(${digits.slice(0, 2)}) ${digits.slice(2)}`
  return `(${digits.slice(0, 2)}) ${digits.slice(2, 7)}-${digits.slice(7)}`
}
