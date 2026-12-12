# Pedidos na Central

O menu **Pedidos** permite cadastrar, consultar, editar, cancelar e distribuir pedidos por filial. Administradores e atendentes recebem `orders.read` e `orders.manage`, sempre limitados às filiais autorizadas. Entregadores consultam e executam somente as viagens do próprio turno, sem acesso ao diretório geral de pedidos.

## Cadastro

1. Selecione a filial na fila de pedidos e clique em **Novo pedido**.
2. Busque um cliente ativo por nome ou telefone, escolha-o no campo **Cliente** e confirme um dos endereços cadastrados. A seleção mostra até vinte resultados; refine a busca para localizar os demais. Caso necessário, cadastre primeiro o cliente na tela Clientes.
3. Informe o canal (ligação, WhatsApp ou outro), o momento e a forma de pagamento combinados. Isso não registra um recebimento nem quitação.
4. Inclua de um a cinquenta itens. Cada item seleciona produto ativo, modalidade habilitada e quantidade inteira positiva. O preço vem do catálogo; não há descontos, taxas ou preço livre nesta etapa. Agrupe linhas do mesmo produto/modalidade na quantidade da própria linha.
5. Na modalidade **Carga**, a quantidade **Devolver depois** pode ser de zero até a quantidade daquele item, somente com autorização atual no cadastro do cliente. A instrução mostra quantos cheios entregar, quantos vazios recolher agora e quantos ficarão para depois. As modalidades de venda de recipiente não exigem retorno.
6. Confira o total e salve. O servidor recalcula os valores com `decimal`, valida produtos, modalidades e versões e gera uma numeração única por empresa, apresentada como `#000001`.

Pagamento posterior exige a autorização atual do cliente e é independente da autorização para devolver recipientes depois. Suas versões são copiadas para o pedido. Alteração concorrente do catálogo é recusada para que o atendente confira os novos preços antes de confirmar. Filiais inativas não aceitam novos pedidos/edições; clientes inativos não podem ser selecionados para salvar um pedido.

## Produtos Comuns — Venda por Unidade

No catálogo, **Tipo do Produto** distingue **Com Recipiente** e **Produto Comum**. Produtos comuns, como carvão embalado, gelo, acendedor e outros itens, possuem um preço de venda por unidade e a modalidade **Venda por Unidade**. Cada pacote ou peça cadastrada corresponde a uma unidade inteira; esta evolução não inclui venda por peso fracionado. O nome pode identificar a embalagem, como “Carvão 3 kg”.

O mesmo pedido pode misturar produtos comuns com gás e água. Para um produto comum, o formulário apresenta somente Venda por Unidade, sem Devolver depois. Estoque, carregamento, reserva, transferência entre veículos e devolução à base usam quantidades em unidades. A confirmação do app respeita os limites do pedido e da carga e não apresenta recolhimento de vazios. Entregas parciais, pagamento e continuação offline seguem o fluxo existente, preservando o tipo nas cópias locais.

O tipo é definido ao cadastrar e não pode ser alterado depois; isso preserva estoque, pedidos e histórico. Para corrigir um tipo cadastrado incorretamente, cadastre outro produto e inative o anterior. Alterar nome, preço e situação continua permitido com controle de versão. Produtos anteriores à migração permanecem Com Recipiente, mantendo os preços e modalidades existentes.

A API recusa preço/modalidade de recipiente em produto comum, quantidade de vazios em estoque/carga/transferência e criação de pendência de recipiente. O banco também protege essas regras. O fluxo de mapas, sugestão de entregador, itinerários e avisos permanece comum aos dois tipos.

## Fila, detalhes e alterações

O histórico aparece diretamente na grade, com versão, ação, responsável e data. Os detalhes exibem o conteúdo atual do pedido.

A fila inicial mostra **Aguardando**; os filtros também permitem consultar Atribuídos, Em Entrega, Entregues, Cancelados ou Todos. Busca e paginação ocorrem no servidor, por filial, com vinte registros por página. A busca aceita cliente, telefone e número; o prefixo `#` pesquisa exclusivamente o número do pedido.

**Detalhes** mostra cliente/telefone, endereço completo, itens, instruções de entrega/retorno, preços, condições combinadas e observações. Esses dados são copiados: alterar o cliente, endereço ou catálogo não altera um pedido já salvo.

Enquanto aguardam distribuição, os pedidos podem ser editados. A edição é uma nova confirmação explícita: o formulário exibe os preços e endereço atuais dos cadastros para conferência. Apenas salvar substitui o conteúdo do pedido; a versão anterior continua no histórico. A filial de origem e a numeração não podem ser alteradas. Produtos/modos indisponíveis precisam ser substituídos ou removidos antes da nova confirmação.

O histórico registra cadastro, edições e cancelamento, com responsável e data. O servidor preserva uma cópia completa de cada versão para auditoria.

A grade consulta o histórico com `summaryOnly=true`: lê apenas versão, ação, responsável e data, sem carregar os documentos JSON de cada versão. A consulta completa permanece disponível para compatibilidade e recuperação de operações já confirmadas.

Cancelar exige motivo e preserva o pedido e todo o histórico. Pedidos cancelados não podem ser reeditados nem cancelados novamente como uma nova operação. Cancelar um pedido desta fila não devolve produtos ao estoque nem cria estorno financeiro, pois esses efeitos ainda não ocorreram.

## Estoque, recipientes e entregas

O fluxo atual usa `pending` (Aguardando), `assigned` (Atribuído), `in_delivery` (Em Entrega), `delivered` (Entregue) e `cancelled` (Cancelado). A pendência de carga é exibida separadamente da situação do pedido.

A fila e os detalhes exibem **Pendência de Entrega**, com quantidades confirmadas, saldo e produtos/modalidades ainda a entregar. Carregar ou repor os produtos resolve a falta de carga, mas preserva a pendência de entrega até a confirmação física. `deliveryProgress` acompanha a listagem, os detalhes, a fila do próprio entregador e os recibos. É calculado a partir dos itens originais e dos resultados confirmados de todas as viagens, sem novas colunas ou migration. A consulta do entregador mantém os detalhes de viagens restritos ao próprio turno.

- Cadastrar/editar/cancelar não altera cheios ou vazios na base, não consome carga de veículo e não cria reserva.
- **Devolver depois** registra uma condição prevista por item; a obrigação no Extrato de Recipientes nasce somente na confirmação da entrega física, conforme os vazios efetivamente não recolhidos.
- **Pagamento posterior** registra uma condição combinada. A confirmação guarda o valor efetivamente entregue e recebido; os detalhes mostram o saldo não recebido. O saldo pode ser recebido parcial ou integralmente no extrato de pagamentos da central, sem alterar os recebimentos originais das viagens.
- A distribuição exige turno aberto na mesma filial, mas aceita carga insuficiente. Reservas protegem a carga existente; o entregador pode iniciar com pendência e confirmar uma entrega parcial.

O extrato manual de recipientes continua disponível para entregas externas já realizadas, conforme [Extrato de Recipientes](recipientes.md). Não lançar manualmente uma obrigação já gerada pela confirmação da entrega.

## Persistência e segurança

`orders`, `order_items` e `order_events` possuem RLS forçada e FKs compostas por empresa. A API valida filial, cliente, endereço do cliente e produto, inclusive por chamada direta. Preços, totais e permissões não são aceitos como afirmações do navegador.

Reenvios usam UUID da operação e hash dos dados normalizados. Uma repetição idêntica devolve o resultado daquela operação sem duplicar pedido ou histórico; reutilização com outros dados é recusada. Um reenvio pode retornar o conteúdo histórico da operação já confirmada: consultar o pedido recupera a versão atual. A versão protege edições/cancelamentos concorrentes; conflitos exigem recarregar e conferir. A numeração é serializada por empresa, inclusive na primeira criação. A lista de produtos é bloqueada em ordem estável para conferir seus preços durante a gravação.

O histórico de versões é protegido no PostgreSQL contra edição/exclusão. A origem, numeração e filial de um pedido não podem ser modificadas; somente pedidos pendentes admitem alteração com incremento de versão. Escritas usam transação, autorização do tenant e CSRF para cookies, conforme os demais módulos.

Rotas sob `/api/v1/tenants/{tenantId}`:

| Método / Caminho | Uso |
| --- | --- |
| `GET /orders?unitId=...&status=pending&search=...&customerId=...&page=1&pageSize=20` | Fila, filtros opcionais e paginação |
| `GET /orders/{id}` | Conteúdo atual com dados copiados e itens |
| `GET /orders/{id}/events?page=1&pageSize=20` | Histórico paginado com cópia completa de cada versão |
| `GET /orders/{id}/events?summaryOnly=true&page=1&pageSize=20` | Histórico paginado somente com metadados; usado pela grade da central |
| `POST /orders` | `{ operationId, details }` |
| `PUT /orders/{id}` | `{ operationId, expectedVersion, details }`; somente pendentes |
| `POST /orders/{id}/cancel` | `{ operationId, expectedVersion, reason }`; somente pendentes |

`details` contém `unitId`, `customerId`, `customerAddressId`, `source`, `paymentTiming`, `paymentMethod`, `notes` opcional e `items`. Cada item informa `productId`, `mode`, `quantity`, `deferredContainerQuantity` e `expectedProductVersion`. Os modos são `exchange`, `full_container`, `empty_container`; o servidor determina preço, subtotal e total.
A exclusividade da numeração usa `FOR NO KEY UPDATE` na empresa, compatível com as verificações de FK de auditorias concorrentes. Isso evita prender um cadastro que já bloqueou o produto/cliente enquanto o pedido aguarda esse registro. Referência técnica: [Bloqueios de linha do PostgreSQL 18](https://www.postgresql.org/docs/18/explicit-locking.html#LOCKING-ROWS).

## Viagens e Pendências de Carga — 28/11/2026

Um pedido pode ser dividido em várias viagens, usando o mesmo entregador em mais de uma viagem ou entregadores diferentes da mesma filial. Em **Atribuir**, informe as quantidades de cada modalidade para a viagem. O que sobrar aparece como **Falta Distribuir**, com a ação **Nova Viagem**. Não é permitido distribuir quantidades acima do pedido original. Cada parte recebe suas próprias instruções de recolhimento e devolução posterior de recipientes, sem duplicar os totais acordados.

A atribuição aceita carga insuficiente. A janela mantém o aviso e as quantidades em **Falta Carregar**; ao salvar, a viagem e o pedido mostram **Pendência de Carga**. Nos detalhes de cada viagem, o card separa os cheios/vazios **Em Posse do Entregador** das quantidades em **Falta Carregar**, usando o saldo físico atual do turno atribuído para cada produto pendente. Esse saldo pode incluir reservas de outras viagens; a pendência respeita a ordem das atribuições. Carregamentos resolvem automaticamente a pendência, usando a ordem de atribuição por turno. Apenas itens fisicamente disponíveis ficam reservados; o saldo livre não fica negativo. Não há transferência automática entre filiais/entregadores.

**Retirar Atribuição** permite selecionar uma viagem não iniciada ou todas as não iniciadas, sempre com motivo. As quantidades ficam disponíveis para redistribuição e as reservas são recalculadas. O histórico é mantido. Antes de iniciar a execução, sem viagens atribuídas o pedido volta para **Aguardando**; após início ou entrega parcial, permanece **Em Entrega**. A carga física não é movimentada pela atribuição/retirada.

- `GET /orders/{id}/assignment-options`: turnos elegíveis da filial e carga disponível, considerando as viagens anteriores.
- `POST /orders/{id}/assign`: `{ operationId, shiftId, expectedVersion, items: [{ orderItemId, quantity }] }`. Omitir `items` distribui todos os itens ainda livres; a central envia as quantidades escolhidas. Aceita pedidos Aguardando ou Atribuídos com itens restantes.
- `POST /orders/{id}/unassign`: `{ operationId, expectedVersion, reason, dispatchId? }`. Omitir `dispatchId` retira todas as viagens ativas.
- As respostas atuais incluem `dispatches`, `unassignedItems` e `assignment.pendingCargo`. A listagem inclui resumos das viagens e `unassignedQuantity`.
- `GET /shifts/{id}/orders?page=1`: fila paginada por viagem, identificada por `dispatchId`/`dispatchNumber`, com somente os itens daquela parte. O total continua sendo o total geral do pedido. O entregador acessa apenas seu próprio turno.

A programação, sozinha, não confirma a execução. O aplicativo agora possui o fluxo abaixo.

## Execução das Viagens — 28/11/2026

O próprio entregador registra **Iniciar Entrega** e **Confirmar Entrega**, com controle de versão por viagem e operação idempotente. O início aceita pendência de carga. A confirmação registra somente as quantidades efetivamente entregues e disponíveis para aquela viagem, vazios recolhidos, valor recebido e forma de recebimento. Reservas de viagens anteriores continuam protegidas. Tudo é salvo na mesma transação, incluindo movimentação da carga, pendências de recipientes, próxima viagem, auditoria e histórico do pedido. A filial de origem permanece inalterada.

O pedido segue **Aguardando → Atribuído → Em Entrega → Entregue**. A confirmação parcial prepara automaticamente uma próxima viagem para o mesmo entregador com o saldo, incluindo somente a autorização de devolução posterior ainda não utilizada. O UUID da confirmação identifica essa continuação, inclusive offline. A central pode retirar essa nova viagem antes do início para redistribuí-la a outros entregadores da mesma filial. Em turno já em conferência, o saldo fica livre para redistribuição. O pedido só fica Entregue quando todos os itens forem entregues; a central mostra o progresso por quantidades. As viagens iniciadas ou confirmadas não podem ser retiradas.

O recebimento é limitado ao valor efetivamente entregue naquela viagem. Saldo não recebido exige autorização de pagamento posterior registrada no pedido, e os detalhes da central mostram o valor pendente. Se o cliente estiver autorizado no pedido, o entregador pode deixar pagamento e recipientes para depois no local, mesmo que a previsão fosse receber tudo na entrega. A quantidade de recipientes prevista permanece no pedido e na viagem; o resultado confirma o recolhimento real. Recipientes não recolhidos geram automaticamente pendências no histórico do cliente, sem nova baixa no estoque da base. Clientes sem autorização continuam obrigados a pagar integralmente e devolver os recipientes. Pagamento e devolução posteriores não impedem a situação Entregue.

O app salva os registros no armazenamento seguro antes de indicar sucesso local, mostra **Aguardando Sincronização** e mantém a fila após reiniciar sem conexão. A sincronização usa os mesmos IDs e dados; repetições não duplicam estoque, recebimento ou pendência. A API sempre revalida empresa, filial, identidade, permissão operacional, versão e propriedade do turno. Conflitos ficam preservados para conferência. Consulte o [fluxo móvel](../src/mobile/README.md#confirmação-de-entrega-e-operação-offline--28112026) para limites do cache e execução em primeiro plano.

- `POST /orders/{order}/dispatches/{trip}/start`: `{ operationId, expectedVersion, occurredAt }`.
- `POST /orders/{order}/dispatches/{trip}/complete`: mesmos campos, `items: [{ orderItemId, deliveredQuantity, collectedQuantity }]`, `paidAmount` e `paymentMethod`.
- A confirmação aceita opcionalmente `containerReturns: [{ productId, quantity }]` para devoluções anteriores. `collectedQuantity` continua restrito aos recipientes da entrega atual. O saldo anterior é limitado ao cliente, produto e filial do pedido; a API fornece `containerReturnBalances` nas viagens do entregador. As baixas usam as pendências mais antigas, ficam vinculadas ao movimento de carga por FK com empresa e aparecem em `dispatches[].containerReturns` e no recibo da confirmação.
- Coletas anteriores ficam discriminadas no histórico de recipientes e vinculadas ao movimento líquido da carga, inclusive quando a venda de um vazio e a coleta de outro resultam em variação física líquida zero. O estoque da base só aumenta quando a carga retorna à filial. O bloqueio compartilhado da filial impede baixar o mesmo saldo simultaneamente no app e na central; reenvios idênticos não duplicam a coleta. A migration `DriverContainerCollections` mantém o histórico imutável, as FKs de empresa e o RLS existentes.
- Horários oficiais de início/recebimento são gerados pelo servidor; os horários do aparelho são guardados separadamente para o registro offline.

## Reposição entre Veículos — 29/11/2026

Na central, **Turnos Operacionais → Carga → Movimentar Carga → Reposição entre Veículos** registra o recebimento de cheios de outro veículo da mesma filial e, opcionalmente, a devolução de vazios à origem. As duas cargas são alteradas atomicamente. A base só é movimentada em carregamentos/devoluções na filial. Quantidades reservadas para outras entregas não podem ser retiradas.

`POST /shifts/{origem}/cargo/replenishments` recebe `operationId`, `toShiftId`, `productId`, `fullQuantity` (cheios origem → destino), `emptyQuantity` (vazios destino → origem), `reason`, `expectedFromVersion` e `expectedToVersion`. Exige `inventory.manage`; o destinatário precisa de turno aberto e acesso operacional ativo. A origem pode estar aberta ou em conferência. Empresa e filial devem ser as mesmas, inclusive nas FKs compostas do banco.

`shift_cargo_transfers` guarda os dados da transferência em colunas, com RLS forçado, histórico imutável e dois movimentos de carga vinculados. Um trigger diferido exige exatamente as duas pontas com deltas opostos por produto. Reenvios usam UUID/hash estáveis; versões e bloqueios ordenados protegem transferências concorrentes. Não há compartilhamento de entregadores ou recipientes entre filiais.

## Pendências e Recebimentos na Central — 30/11/2026

A fila de **Pedidos** exibe separadamente a entrega, o **Pagamento Pendente** em reais e os **Recipientes a Devolver** em unidades. Os atalhos acima da fila mostram os totais de todos os pedidos da filial e selecionam todas as situações, incluindo pedidos entregues. Os filtros de pendências são aplicados no servidor antes da paginação. A busca e o filtro de situação continuam disponíveis para refinar a consulta.

Clique no destaque financeiro para abrir **Pagamentos do Cliente** já no pedido selecionado, ou acesse **Clientes → Pagamentos** para consultar a filial. **Registrar Recebimento** aceita parte ou todo o saldo, com forma de recebimento, observação, data e responsável. O saldo é o valor dos produtos efetivamente entregues menos os recebimentos nas viagens e na central; produtos ainda não entregues não geram cobrança. Recebimentos acima do saldo, valores com mais de duas casas e formas inválidas são recusados. A listagem de clientes mostra os saldos da filial selecionada e permite filtrar clientes com pagamentos ou recipientes pendentes, inclusive inativos.

O destaque de recipientes abre o extrato filtrado pelo pedido e filial. A devolução reduz a quantidade pendente e recebe os vazios no estoque da filial. Pagamento e devolução são independentes: baixar um não quita o outro e não muda a situação operacional Entregue. Os detalhes das viagens preservam o recebido no momento da entrega; **Pendências Atuais** mostra o saldo atualizado.

- `GET /customers/{customer}/payments?unitId=&status=pending|all&orderId=&page=&pageSize=`: pedidos com entrega registrada e saldo consolidado do cliente na filial.
- `GET /customers/{customer}/payments/history?unitId=&orderId=&page=&pageSize=`: recebimentos posteriores registrados pela central.
- `POST /orders/{order}/payments`: `{ operationId, amount, expectedPendingPayment, method: cash|card|pix, notes }`.
- `GET /orders?...&obligation=all|payment|containers|any`: filtro de pendências e `obligationsSummary` da filial, independente dos filtros da fila.
- `GET /customers?...&unitId=&obligation=all|payment|containers|any`: saldos limitados às filiais autorizadas; sem `unitId`, agrega somente filiais acessíveis.
- Extratos de recipientes também aceitam `orderId` para consultar somente a origem selecionada.

`customers.payments.read` e `customers.payments.manage` são atribuídas a administradores e atendentes. Entregadores não têm acesso a esses extratos/lançamentos. `order_payments` usa colunas tipadas, `numeric(12,2)`, FKs compostas de empresa/filial/pedido, índices para saldo/histórico, RLS forçado e histórico imutável. O bloqueio do pedido, o saldo esperado e o UUID/hash da operação protegem recebimentos concorrentes e repetições após perda de resposta. O banco também recusa recebimentos acima do saldo entregue.

### Consulta de Viagens do Entregador

`GET /shifts/{shift}/orders?status=active|assigned|in_delivery|delivered|all&page=` filtra a situação da viagem no servidor, antes da paginação fixa de 20 resultados. Sem `status`, preserva a consulta completa dos clientes existentes. `active` inclui somente atribuídas e em entrega; `delivered` ordena pelas conclusões mais recentes. As verificações de entregador, empresa e filial permanecem obrigatórias. O app usa a consulta ativa na abertura e consulta os concluídos somente ao expandir sua seção.
