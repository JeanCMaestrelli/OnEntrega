# Pedidos na Central

O menu **Pedidos** permite cadastrar, consultar, editar e cancelar pedidos por filial. Administradores e atendentes recebem `orders.read` e `orders.manage`, sempre limitados às filiais autorizadas. Entregadores ainda não recebem o diretório de pedidos: o acesso às entregas atribuídas depende do futuro módulo de jornada/distribuição.

## Cadastro

1. Selecione a filial na fila de pedidos e clique em **Novo pedido**.
2. Busque um cliente ativo por nome ou telefone, escolha-o no campo **Cliente** e confirme um dos endereços cadastrados. A seleção mostra até vinte resultados; refine a busca para localizar os demais. Caso necessário, cadastre primeiro o cliente na tela Clientes.
3. Informe o canal (ligação, WhatsApp ou outro), o momento e a forma de pagamento combinados. Isso não registra um recebimento nem quitação.
4. Inclua de um a cinquenta itens. Cada item seleciona produto ativo, modalidade habilitada e quantidade inteira positiva. O preço vem do catálogo; não há descontos, taxas ou preço livre nesta etapa. Agrupe linhas do mesmo produto/modalidade na quantidade da própria linha.
5. Na modalidade **Carga**, a quantidade **Devolver depois** pode ser de zero até a quantidade daquele item, somente com autorização atual no cadastro do cliente. A instrução mostra quantos cheios entregar, quantos vazios recolher agora e quantos ficarão para depois. As modalidades de venda de recipiente não exigem retorno.
6. Confira o total e salve. O servidor recalcula os valores com `decimal`, valida produtos, modalidades e versões e gera uma numeração única por empresa, apresentada como `#000001`.

Pagamento posterior exige a autorização atual do cliente e é independente da autorização para devolver recipientes depois. Suas versões são copiadas para o pedido. Alteração concorrente do catálogo é recusada para que o atendente confira os novos preços antes de confirmar. Filiais inativas não aceitam novos pedidos/edições; clientes inativos não podem ser selecionados para salvar um pedido.

## Fila, detalhes e alterações

O histórico aparece diretamente na grade, com versão, ação, responsável e data. Os detalhes exibem o conteúdo atual do pedido.

A fila inicial mostra **Aguardando**; os filtros permitem consultar cancelados ou todos. Busca e paginação ocorrem no servidor, por filial, com vinte registros por página. A busca aceita cliente, telefone e número; o prefixo `#` pesquisa exclusivamente o número do pedido.

**Detalhes** mostra cliente/telefone, endereço completo, itens, instruções de entrega/retorno, preços, condições combinadas e observações. Esses dados são copiados: alterar o cliente, endereço ou catálogo não altera um pedido já salvo.

Enquanto aguardam distribuição, os pedidos podem ser editados. A edição é uma nova confirmação explícita: o formulário exibe os preços e endereço atuais dos cadastros para conferência. Apenas salvar substitui o conteúdo do pedido; a versão anterior continua no histórico. A filial de origem e a numeração não podem ser alteradas. Produtos/modos indisponíveis precisam ser substituídos ou removidos antes da nova confirmação.

O histórico registra cadastro, edições e cancelamento, com responsável e data. O servidor preserva uma cópia completa de cada versão para auditoria.

A grade consulta o histórico com `summaryOnly=true`: lê apenas versão, ação, responsável e data, sem carregar os documentos JSON de cada versão. A consulta completa permanece disponível para compatibilidade e recuperação de operações já confirmadas.

Cancelar exige motivo e preserva o pedido e todo o histórico. Pedidos cancelados não podem ser reeditados nem cancelados novamente como uma nova operação. Cancelar um pedido desta fila não devolve produtos ao estoque nem cria estorno financeiro, pois esses efeitos ainda não ocorreram.

## Estoque, recipientes e entregas

Esta etapa implementa o cadastro e a fila. Os estados disponíveis são `pending` (aguardando) e `cancelled`. Não há atribuição de entregador, reservas, aceite, confirmação de entrega ou recebimentos nesta implementação.

- Cadastrar/editar/cancelar não altera cheios ou vazios na base, não consome carga de veículo e não cria reserva.
- **Devolver depois** registra uma condição prevista por item; ainda não cria obrigação no Extrato de Recipientes. A obrigação deverá ser criada conforme a futura entrega física confirmada, evitando cobrar retorno de pedido não entregue.
- **Pagamento posterior** registra uma condição combinada; ainda não cria dívida consolidada no extrato financeiro.
- A distribuição respeitará a mesma filial e uma jornada ativa com estoque elegível. Sem jornada/carga implementadas, os pedidos permanecem na fila, inclusive quando o estoque de base está zerado.

O extrato manual de recipientes continua disponível para entregas externas já realizadas, conforme [Extrato de Recipientes](recipientes.md). Não usar os dois fluxos para lançar a mesma obrigação quando houver integração automática futura.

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
