# Extrato de Recipientes

O cadastro de clientes possui a opção **Autorizar devolução posterior de recipiente**, independente da autorização para pagamento posterior. Começa desmarcada. Somente um administrador com acesso a todas as unidades e a permissão `customers.containers.policy.manage` pode alterá-la. A alteração tem versão própria e auditoria; edições que omitem o campo preservam a autorização.

Na lista de clientes, **Recipientes** abre o **Extrato de Recipientes**. Selecione a filial para consultar seus saldos por produto, as pendências e o histórico. As situações são **Pendente**, **Parcialmente Devolvido** e **Devolvido**. Os filtros não alteram o resumo total por produto da filial. O histórico mostra data, responsável, produto, referência, quantidade, motivo e quantidade que continuou pendente naquela origem. Listas e histórico têm paginação no servidor.

## Registrar pendência

Enquanto pedidos e entregas não estão implementados, o administrador registra manualmente os recipientes que já ficaram com o cliente. Deve informar filial, produto, quantidade inteira positiva e motivo; pode informar uma referência da entrega externa. Essa referência é uma anotação, não um pedido criado pelo sistema. O lançamento exige cliente ativo e autorizado, filial ativa e acesso à filial. Pode referenciar um produto inativo, pois pode representar uma obrigação anterior.

Registrar uma pendência não movimenta cheios nem vazios e não cobra pelo recipiente. Não registrar uma nova entrega dessa forma nem repetir a saída física que já foi anotada no estoque. Não se presume saldo inicial ou pendências a partir de cadastros antigos.

## Receber devolução

Use **Receber** na pendência correspondente e informe a quantidade e o motivo. Confirme somente recipientes vazios já recebidos fisicamente na base da filial de origem. A quantidade pode ser parcial e nunca pode exceder o saldo daquela pendência.

A mesma transação reduz a pendência, registra o evento no extrato, aumenta os vazios da base e acrescenta uma entrada ao histórico do estoque. Não altera cheios nem cria pagamento ou recebimento financeiro. Não lançar novamente a mesma devolução manualmente no estoque. O lançamento do estoque identifica a pendência por seu ID e o extrato mantém o ID da movimentação física.

Desativar o cliente/produto ou revogar sua autorização não apaga obrigações anteriores e não impede devolvê-las. Filial inativa permite consulta, mas exige reativação antes de receber estoque. Não há compensação entre produtos, clientes, empresas ou filiais.

## Acessos e histórico

- Administradores: consultam e registram nas filiais autorizadas (`customers.containers.read` e `customers.containers.manage`). O recebimento também exige `inventory.manage`.
- Atendentes: consultam nas filiais autorizadas, sem registrar pendências ou devoluções.
- Entregadores: não recebem acesso ao diretório/extrato nesta etapa.
- Os lançamentos não têm edição ou exclusão. A origem da pendência e os eventos do histórico são protegidos no banco contra alterações; a quantidade devolvida e sua versão evoluem pelos recebimentos. Ajustes e estornos autorizados serão tratados em uma evolução própria.

As tabelas `customer_container_debts` e `customer_container_entries` têm RLS forçada e chaves compostas por empresa para os vínculos a cliente, filial, produto, responsável e movimentação de estoque. Reenvios usam um identificador de operação e o hash dos dados: uma repetição idêntica devolve o registro existente, e a reutilização com dados diferentes é recusada. Versão da pendência e bloqueio da filial serializam recebimentos concorrentes, inclusive o primeiro saldo de estoque. Um conflito ou falha no estoque desfaz toda a operação.

Rotas sob `/api/v1/tenants/{tenantId}/customers/{customerId}/containers`:

| Método / Caminho | Uso |
| --- | --- |
| `GET ?unitId=...&status=all&page=1&pageSize=20` | Pendências e saldos por produto; situações `all`, `pending` (inclui parciais), `partial`, `returned` |
| `GET /history?unitId=...&debtId=...&page=1&pageSize=20` | Histórico, com filtro opcional por origem |
| `POST` | Pendência manual: `operationId`, `unitId`, `productId`, `quantity`, `reason`, `reference` opcional |
| `POST /{debtId}/returns` | Devolução na base: `operationId`, `quantity`, `reason`, `expectedVersion` |

## Integrações futuras

Pedidos deverão registrar a autorização por item e criar a pendência apenas conforme a entrega física confirmada. O aplicativo mostrará quantidades a recolher agora e a devolver depois. Recolhimentos na rua entrarão primeiro na custódia do veículo; somente o descarregamento dará entrada na base. Nenhum desses fluxos de pedido, veículo, jornada ou sincronização offline está implementado pelo extrato manual da central.

Na futura conferência de jornada, recipientes documentados como pendentes com clientes não serão tratados como falta do entregador. Exemplo: dez águas entregues, oito vazios recolhidos e duas devoluções posteriores autorizadas correspondem a oito vazios no veículo e duas pendências com clientes. Essas obrigações podem continuar abertas após a jornada ser conferida e encerrada.
