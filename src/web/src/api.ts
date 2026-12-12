let csrf: string | null = null

export class ApiError extends Error {
  constructor(public status: number, message: string, public code?: string) { super(message) }
}

const messages: Record<string, string> = {
  PasswordMismatch: 'A senha atual está incorreta.',
  PasswordTooShort: 'Use uma senha com pelo menos 12 caracteres.',
  PasswordRequiresDigit: 'Inclua um número na senha.',
  PasswordRequiresNonAlphanumeric: 'Inclua um símbolo na senha.',
  PasswordRequiresUpper: 'Inclua uma letra maiúscula na senha.',
  PasswordRequiresLower: 'Inclua uma letra minúscula na senha.',
  DuplicateUserName: 'Este e-mail ou celular já possui um acesso cadastrado.',
  DuplicateEmail: 'Este e-mail já possui um acesso cadastrado.',
}

export async function refreshCsrf(): Promise<void> {
  const response = await fetch('/api/v1/auth/csrf', { credentials: 'same-origin', cache: 'no-store' })
  if (!response.ok) throw new ApiError(response.status, 'Não foi possível preparar uma conexão segura. Tente novamente.')
  csrf = (await response.json()).token
}

export async function csrfHeaders(): Promise<Record<string, string>> {
  await refreshCsrf()
  return { 'X-CSRF-TOKEN': csrf! }
}

interface Options { method?: string; body?: unknown; signal?: AbortSignal; quiet401?: boolean }
export async function api<T>(path: string, options: Options = {}): Promise<T> {
  const method = options.method ?? 'GET'
  if (method !== 'GET' && !csrf) await refreshCsrf()
  let response: Response
  try {
    response = await fetch('/api/v1' + path, {
      method, credentials: 'same-origin', cache: 'no-store', signal: options.signal,
      headers: {
        ...(options.body !== undefined ? { 'Content-Type': 'application/json' } : {}),
        ...(method !== 'GET' && csrf ? { 'X-CSRF-TOKEN': csrf } : {}),
      },
      body: options.body !== undefined ? JSON.stringify(options.body) : undefined,
    })
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw new ApiError(0, 'Não foi possível conectar à central. Confira sua conexão e tente novamente.')
  }
  if (!response.ok) {
    const problem = await response.json().catch(() => ({}))
    const code = problem.code as string | undefined
    let message = problem.message ?? ''
    if (code === 'shift_version_conflict') message = 'Este turno foi alterado. Atualize a lista e confira os dados antes de continuar.'
    else if (code === 'shift_cargo_pending') message = 'Há carga em posse do entregador. Registre a devolução de todos os produtos e recipientes antes de encerrar o turno.'
    else if (code === 'shift_orders_pending') message = 'Há pedidos atribuídos a este turno. Resolva as atribuições antes de encerrar.'
    else if (code === 'assignment_shift_unavailable') message = 'O turno ou o acesso do entregador mudou. Atualize os entregadores disponíveis antes de atribuir.'
    else if (code === 'assignment_quantities_invalid') message = 'Confira as quantidades desta viagem. Elas não podem ultrapassar os itens que faltam distribuir.'
    else if (code === 'order_fully_assigned') message = 'Todos os itens já estão distribuídos. Retire a atribuição de uma viagem antes de redistribuir suas quantidades.'
    else if (code === 'order_not_assigned') message = 'Este pedido não está mais atribuído. Atualize os pedidos antes de continuar.'
    else if (code === 'cargo_reserved') message = 'Essa quantidade está reservada para outras entregas. Confira as atribuições antes de devolver ou transferir a carga.'
    else if (code === 'cargo_version_conflict') message = 'A carga ou o estoque mudou. Carregue os saldos atuais e confira o histórico antes de continuar.'
    else if (code === 'cargo_operation_conflict') message = 'Esta operação já foi utilizada. Confira o histórico antes de registrar uma nova transferência.'
    else if (code === 'cargo_shift_unavailable') message = 'Confira os turnos e os acessos. O destinatário da reposição precisa estar com turno aberto; turnos encerrados não podem ser movimentados.'
    else if (code === 'cargo_registration_inactive') message = 'A filial ou o produto está inativo. Somente devoluções à base são permitidas.'
    else if (code === 'cargo_insufficient') message = 'Saldo insuficiente na origem. Confira os cheios e vazios da filial e da carga.'
    else if (code === 'shift_close_not_requested') message = 'Solicite o fechamento do turno antes de confirmar a conferência.'
    else if (code === 'vehicle_active_shift') message = 'Encerre e confira o turno ativo antes de transferir ou desativar este veículo.'
    else if (code === 'version_conflict') message = 'Esta unidade foi alterada por outra pessoa. Atualize os dados antes de salvar novamente.'
    else if (code === 'tenant_version_conflict') message = 'Esta empresa foi alterada por outra pessoa. Atualize os dados antes de salvar novamente.'
    else if (code === 'member_version_conflict') message = 'Este integrante foi alterado por outra pessoa. Atualize os dados antes de salvar novamente.'
    else if (code === 'vehicle_version_conflict') message = 'Este veículo foi alterado por outra pessoa. Atualize os dados antes de salvar novamente.'
    else if (code === 'customer_version_conflict') message = 'Este cliente foi alterado por outra pessoa. Atualize os dados antes de salvar novamente.'
    else if (code === 'order_version_conflict') message = 'Este pedido foi alterado por outra pessoa. Carregue a versão atual e confira os dados antes de continuar.'
    else if (code === 'order_operation_conflict') message = 'Esta operação já foi registrada com outros dados. Consulte os pedidos e o histórico antes de iniciar outra operação.'
    else if (code === 'order_not_pending') message = 'Este pedido não está na situação Aguardando e não pode ser alterado ou cancelado por esta ação.'
    else if (code === 'order_catalog_changed') message = 'O catálogo foi alterado. Atualize os produtos e confira os preços antes de salvar.'
    else if (code === 'order_product_mode_invalid') message = 'A modalidade não corresponde ao tipo do produto. Atualize os produtos antes de salvar.'
    else if (code === 'order_customer_inactive') message = 'O cliente está inativo. Selecione um cliente ativo antes de salvar.'
    else if (code === 'order_unit_inactive') message = 'Esta filial está inativa e não pode receber novos pedidos ou edições.'
    else if (code === 'order_credit_not_authorized') message = 'O cliente não está autorizado para pagamento posterior.'
    else if (code === 'order_containers_not_authorized') message = 'O cliente não está autorizado para devolução posterior de recipiente.'
    else if (code === 'payment_balance_conflict') message = 'O saldo deste pedido foi alterado. Volte ao extrato e confira os recebimentos antes de continuar.'
    else if (code === 'payment_operation_conflict') message = 'Este lançamento já foi utilizado. Confira o histórico de recebimentos antes de continuar.'
    else if (code === 'payment_exceeds_pending') message = 'O valor recebido excede o saldo pendente deste pedido.'
    else if (code === 'container_version_conflict') message = 'Esta pendência recebeu outra devolução. Volte ao extrato e confira o saldo atual.'
    else if (code === 'container_operation_conflict') message = 'Esta identificação de operação já foi utilizada. Volte ao extrato e confira o histórico antes de continuar.'
    else if (code === 'container_not_authorized') message = 'O cliente precisa estar ativo e autorizado para devolução posterior de recipiente.'
    else if (code === 'container_return_exceeds_pending') message = 'A quantidade devolvida excede a pendência. Confira o saldo no extrato.'
    else if (code === 'product_version_conflict') message = 'Este produto foi alterado por outra pessoa. Atualize os dados antes de salvar novamente.'
    else if (code === 'product_code_exists') message = 'Este código já pertence a um produto desta empresa, inclusive se estiver inativo.'
    else if (code === 'stock_version_conflict') message = 'O estoque foi movimentado por outra pessoa. Carregue o saldo atual antes de registrar novamente.'
    else if (code === 'stock_operation_conflict') message = 'Esta operação já foi registrada com outros dados. Carregue o saldo atual e confira o histórico antes de continuar.'
    else if (code === 'stock_insufficient') message = 'Saldo insuficiente na filial. A saída não pode deixar quantidades negativas.'
    else if (code === 'stock_unit_inactive') message = 'Esta filial está inativa. Reative-a antes de registrar movimentações.'
    else if (code === 'vehicle_plate_exists') message = 'Esta placa já está cadastrada nesta empresa, inclusive em veículos inativos. Edite o cadastro existente.'
    else if (code === 'membership_exists') message = 'Este acesso já está vinculado à empresa, inclusive se estiver revogado.'
    else if (code === 'member_phone_exists') message = 'Este celular já possui uma conta. Para vinculá-la sem alterar a senha, marque “Já possui acesso ao sistema”.'
    else if (response.status === 401) message = 'Sua sessão terminou. Entre novamente para continuar.'
    else if (response.status === 403) message = 'Seu perfil não permite realizar esta ação.'
    else if (response.status === 404) message = 'Este registro não está disponível ou seu acesso foi removido.'
    else if (response.status === 429) message = 'Muitas tentativas em pouco tempo. Aguarde um minuto e tente novamente.'
    else if (problem.errors) {
      const keys = Object.keys(problem.errors)
      message = keys.map(key => messages[key]).filter(Boolean).join(' ') || 'Confira os campos preenchidos e tente novamente.'
    }
    else if (response.status === 400 && problem.title && !problem.title.startsWith('One or more')) message = problem.title
    if (!message || response.status >= 500) message = 'Não foi possível concluir a solicitação. Tente novamente em instantes.'
    if (response.status === 401 && !options.quiet401) window.dispatchEvent(new Event('session-expired'))
    throw new ApiError(response.status, message, code)
  }
  if (response.status === 204 || response.headers.get('content-length') === '0') return undefined as T
  const text = await response.text()
  return text ? JSON.parse(text) as T : undefined as T
}

export function clearCsrf() { csrf = null }
export function errorMessage(error: unknown): string {
  return error instanceof ApiError ? error.message : 'Não foi possível concluir a ação. Tente novamente.'
}
