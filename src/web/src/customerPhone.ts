export function customerPhoneDigits(value: string): string { return value.replace(/\D/g, '').slice(0, 11) }
export function formatCustomerPhone(value: string | null): string {
  const digits = customerPhoneDigits(value ?? '')
  if (!digits) return ''
  if (digits.length <= 2) return `(${digits}`
  const local = digits.slice(2), split = digits.length === 11 ? 5 : 4
  return `(${digits.slice(0, 2)}) ${local.length > split ? `${local.slice(0, split)}-${local.slice(split)}` : local}`
}
