export type ProductKind = 'container' | 'standard'
export const productKindLabel = (kind?: ProductKind) => kind === 'standard' ? 'Produto Comum' : 'Com Recipiente'
export function stockQuantities(full: number, empty: number, kind?: ProductKind): string {
  const format = (n: number) => n.toLocaleString('pt-BR')
  return kind === 'standard' ? `${format(full)} ${full === 1 ? 'unidade' : 'unidades'}`
    : `${format(full)} ${full === 1 ? 'cheio' : 'cheios'} · ${format(empty)} ${empty === 1 ? 'vazio' : 'vazios'}`
}
