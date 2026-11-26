# OnEntrega — Modelo de dados inicial

Data: 19/11/2026. Estado: modelo completo de referência; as entidades iniciais de acesso já possuem migrations. Consulte o [estado da implementação](desenvolvimento.md) para o recorte entregue.

Base funcional: [especificação da primeira versão](especificacao-v1.md). Organização do código e operações: [arquitetura do backend](arquitetura-backend-v1.md).

As entidades abaixo traduzem o escopo acordado. Regras ainda não decididas estão identificadas como propostas. Os nomes de tabelas são lógicos e poderão ser ajustados no mapeamento do Entity Framework Core.

## 1. Convenções

- PostgreSQL central; um banco e um conjunto de tabelas compartilhados, como proposta inicial de multitenancy.
- `id` em UUID para entidades, inclusive registros produzidos offline. Identificador não substitui autorização.
- Toda tabela operacional possui `tenant_id NOT NULL`, inclusive tabelas filhas. Catálogos globais da plataforma e identidade global são exceções explícitas.
- Relacionamentos operacionais usam chave composta `(tenant_id, referencia_id)` apontando para `(tenant_id, id)`. Isso impede vincular um pedido da empresa A a um cliente da B, mesmo por erro de programação.
- Dinheiro: `decimal` em C# e moeda BRL. O preço base implementado usa `numeric(12,2)`; valores financeiros futuros têm `numeric(18,2)` como referência. Não usar ponto flutuante no backend para valores financeiros.
- Quantidades de botijões e galões em unidades inteiras. Produtos fracionáveis exigirão extensão do modelo.
- Datas de eventos em `timestamptz`, normalizadas em UTC; apresentação no fuso configurado da empresa. Horário observado no aparelho e horário de recepção no servidor são campos separados.
- Registros mutáveis relevantes possuem `version bigint`, incrementada pelo servidor e usada para detectar alterações concorrentes. Não representa o horário do celular.
- Cadastros podem ser inativados. Pedidos, movimentos e recebimentos não são apagados em cascata; correções preservam histórico.
- Campos de autoria referenciam o vínculo do usuário com a empresa. Processos automáticos identificam também sua origem.

## 2. Empresa e acesso

| Entidade | Campos ou relações essenciais | Regras |
| --- | --- | --- |
| `tenants` | nome fantasia (`name`), razão social (`legal_name`), identificação, situação de acesso, fuso | Empresa contratante; raiz do isolamento. Razão social obrigatória em novos cadastros e anulável para registros anteriores |
| `units` | tenant, nome, endereço resumido, CEP, rua, número, bairro, cidade, UF, situação | Ponto de distribuição; empresa possui uma ou mais unidades. Campos estruturados anuláveis preservam endereços antigos |
| `users` | identidade autenticada, nome, situação | Identidade global; credenciais geridas pelo mecanismo de autenticação escolhido |
| `tenant_memberships` | tenant, usuário, nome específico da empresa, situação, versão | Único por `(tenant_id, user_id)`; identidade global não concede acesso operacional |
| `membership_units` | tenant, vínculo, unidade | Unidades autorizadas do usuário |
| `roles` / `role_permissions` | tenant, nome do perfil, códigos de permissões | Perfis por empresa; permissões disponíveis definidas pela aplicação |
| `membership_roles` | tenant, vínculo, perfil | Um vínculo pode receber perfis autorizados |
| `platform_admins` | usuário, situação | Acesso à administração comercial da plataforma, separado das permissões operacionais |

Proposta: uma identidade pode participar de mais de uma empresa, mas cada sessão operacional possui um contexto de empresa validado. A troca de empresa requer autorização e separação do armazenamento local. Não listar clientes ou veículos de empresas diferentes em uma consulta operacional.

A plataforma cria o responsável inicial. O administrador da empresa pode criar a identidade de um funcionário e seu vínculo/perfil/unidades pela central, atomicamente. Se o celular já pertence a uma conta, a criação é recusada e o vínculo deve ser solicitado explicitamente, sem substituir senha ou dados globais.

## 3. Clientes e catálogo

| Entidade | Campos ou relações essenciais | Regras |
| --- | --- | --- |
| `customers` | tenant, nome, telefone normalizado, observações, permite pagamento posterior, versão da permissão, situação e versão cadastral | Implementado; não exige login; alteração de crédito exige permissão, escopo de todas as unidades e auditoria |
| `customer_addresses` | tenant, cliente, identificação, CEP/rua/número/bairro/cidade/UF, complemento, referência, principal e situação | Implementado; vários endereços por cliente, FK composta e remoção lógica; coordenadas ficam para o módulo de rotas |
| `catalog_products` | tenant, código, nome, exchange_price, full_container_price, empty_container_price, situação e versão | Implementado: cadastro único; preço nulo desabilita a modalidade, preço positivo com até duas casas e código único na empresa; ativo exige ao menos uma modalidade |

Exemplo: Gás 13 kg é um único produto. Os futuros saldos separam condições cheio e vazio por local. A modalidade Carga entrega um cheio e recebe um vazio; venda de recipiente + carga entrega cheio sem retorno; venda de recipiente vazio entrega vazio sem retorno. Preços são independentes. Receber um vazio não cria um cheio.

O cadastro `customers` também possui `allow_container_return_later` e `container_policy_version`, independentes do crédito financeiro. O [Extrato de Recipientes](recipientes.md) manual da central está implementado:

| Entidade | Campos ou relações essenciais | Regras |
| --- | --- | --- |
| `customer_container_debts` | tenant/ID, cliente, filial, produto, quantidade original, quantidade devolvida, versão, versão da autorização, referência e criação | Origem imutável; saldo calculado como original menos devolvido; quantidades inteiras, sem saldo negativo |
| `customer_container_entries` | tenant/ID de operação, pendência, tipo, quantidade, saldo após evento, motivo, hash, responsável/nome e momento; movimentação de estoque nas devoluções | Histórico imutável; pendência manual não altera estoque; devolução na base e entrada de vazios na mesma transação, com reenvio idempotente |

Ambas têm RLS forçada e FKs compostas por tenant. A integração de origem com itens de pedido e a custódia em veículos ainda serão implementadas; a referência manual não substitui uma FK de pedido. Os registros não representam dívida financeira.

Clientes pertencem à empresa e são compartilhados pelas suas filiais. O telefone permite busca e alerta de possível duplicidade, sem unicidade obrigatória, pois famílias podem compartilhar contato. A implementação aceita contato fixo ou celular com DDD, até dez endereços por cliente e exatamente um principal. O catálogo também pertence à empresa e é compartilhado entre filiais, com preços por modalidade. Preços específicos por filial continuam pendentes. A migration UnifiedProductSales preserva os cadastros antigos em legacy_products/legacy_stock_items e transfere os preços conforme a regra de retorno anteriormente cadastrada, sem inferir pares por nome. Itens cheios/outros sem preço viram produtos inativos para configuração.

## 4. Veículos e turnos operacionais

| Entidade | Campos ou relações essenciais | Regras |
| --- | --- | --- |
| `vehicles` | tenant, unidade, nome, placa normalizada, tipo, situação, versão | Implementado: placa obrigatória e única na empresa, exibição formatada na API, nome livre em caixa alta, filial com FK composta e RLS |
| `vehicle_capacity_rules` | tenant, veículo, configuração de capacidade | Estrutura lógica; parâmetros reais e regras de combinação ainda serão definidos |
| `operational_shifts` | tenant, unidade, veículo, vínculo e identidade global do entregador, abertura, fechamento, estado, versão | Turno identifica custódia e operação, sem apurar horas trabalhadas; identidade global deve corresponder ao usuário do vínculo |
| `shift_reconciliations` | tenant, turno, responsável, momento, situação, justificativa | Conferência final e diferenças; valores esperados são calculados a partir dos registros |
| `shift_stock_counts` | tenant, conferência, local, item, quantidade contada | Uma contagem não altera saldo sem movimentação de ajuste autorizada |
| `shift_payment_counts` | tenant, conferência, forma, valor conferido | Conferência manual; não representa conciliação automática da maquininha |

Decisão confirmada para o piloto: um entregador não pode ter dois turnos ativos simultaneamente em todo o sistema, mesmo em empresas, filiais ou aparelhos diferentes. Sua identidade global é a chave dessa exclusividade, preservando os múltiplos vínculos cadastrais. Um veículo também não pode ter dois turnos ativos na mesma empresa. Aplicar restrições únicas parciais aos estados que mantêm custódia, incluindo fechamento pendente; a restrição do entregador não deve incluir o tenant na chave. A integridade deve garantir que a identidade global corresponde ao usuário do vínculo do turno. Alteração do responsável exige passagem de carga registrada; não substituir o entregador no turno histórico.

Sair do aplicativo, trocar a empresa selecionada ou solicitar fechamento não libera a exclusividade. Somente o encerramento definitivo, com entregas resolvidas, carga conferida e pendências de sincronização/conferência tratadas, permite abrir outro turno. A implementação dessa regra pertence ao módulo operacional ainda não desenvolvido.

Na tela: **Moto azul · AAA-0505 · João**. O vínculo ao turno fornece o nome do entregador; não gravá-lo como proprietário permanente do veículo.

Regra confirmada para o piloto: o turno do entregador e o veículo pertencem à mesma filial. A atribuição de um pedido exige essa mesma unidade, ainda que o usuário tenha acesso administrativo a várias. Cheios e vazios permanecem na custódia da filial do turno e retornam à sua base; não haverá atendimento ou movimentação entre filiais nesta etapa.

## 5. Pedidos e execução

Recorte implementado: [Pedidos na Central](pedidos.md), com `orders`, `order_items` e `order_events`. O pedido guarda endereço/cliente/preços copiados, modalidades, quantidade prevista para retorno posterior, condições de pagamento e versões das autorizações. Eventos têm cópia completa imutável de cada revisão. Estados atuais: `pending` e `cancelled`; a edição explícita de pendente reconfirma os dados atuais dos cadastros e preserva a revisão anterior. A fila ainda não reserva estoque, confirma entrega ou cria pendência física/financeira. As atribuições, relatos e estados operacionais adicionais descritos abaixo continuam como evolução.

| Entidade | Campos ou relações essenciais | Regras |
| --- | --- | --- |
| `orders` | tenant, unidade, cliente, número, origem, endereço e coordenadas copiados, total, pagamento combinado, estado, versão | Número único por empresa; endereço e condições preservados mesmo após editar cadastro |
| `order_items` | tenant, pedido, produto, modalidade exchange/full_container/empty_container, condição entregue, descrição e preço copiados, quantidade, total, quantidade de vazios esperada | Modalidade explícita ao entregador; preço e expectativa de retorno congelados por item, sem mudar quando o catálogo for editado |
| `delivery_assignments` | tenant, pedido, turno, estado, revisão, horários de envio/recepção/aceite, motivo de término | Histórico de atribuições; no máximo uma ativa por pedido |
| `delivery_reports` | tenant, pedido, atribuição, operação de sincronização, horários, resultado, estado de revisão | Relato do ocorrido, preservado mesmo quando os efeitos aguardam reconciliação |
| `delivery_report_items` | tenant, relato, item do pedido, quantidade entregue | Validação contra os itens e a atribuição recebidos pelo aparelho |
| `delivery_report_containers` | tenant, relato, item de vazio, quantidade recebida | Quantidade real de recipientes retornados |
| `credit_authorizations` | tenant, pedido, cliente, autorizador, limite/escopo autorizado, versão, motivo, validade | Exceção de pagamento posterior, disponível offline quando previamente sincronizada |
| `order_events` | tenant, pedido, tipo, ator, horários, detalhes mínimos | Histórico de transições e ocorrências |

O snapshot do pedido inclui a versão da permissão de pagamento posterior consultada no momento da atribuição. Isso permite revisar mudanças ocorridas enquanto o aparelho estava offline.

Separar:

- **Estado operacional:** aguardando, aguardando aceite, aceito, em entrega, entregue ou cancelado.
- **Estado financeiro:** derivado das cobranças, ajustes e alocações de recebimentos.
- **Estado de sincronização/revisão:** registro local pendente, recebido, aplicado ou requer revisão.

Cancelamento solicitado após aceite, ou quando a tarefa possa ter chegado ao aplicativo sem confirmação central, é um pedido de interrupção; não equivale a cancelamento confirmado. A falta de aceite sincronizado não prova que não houve aceite local. Proposta: um relato de conclusão é consolidado por pedido na V1. Entrega parcial física é preservada como ocorrência para decisão da central, sem marcar automaticamente o pedido como integralmente entregue.

## 6. Estoque e reservas

Recorte implementado inicialmente: `unit_stock_balances` mantém um saldo de base por `(tenant_id, unit_id, product_id)`, com cheios, vazios e versão. `unit_stock_movements` mantém o histórico imutável de entradas, saídas e contagens, com deltas, saldos resultantes, motivo, vínculo responsável, horário e identificador da operação. Ambos usam RLS e FKs compostas; leituras também respeitam as filiais autorizadas na API. Quantidades físicas são inteiras e não negativas. Produtos inativos continuam consultáveis e conferíveis. Reservas, locais de veículo/trânsito e integração com pedidos/turnos abaixo ainda são o modelo de evolução.

| Entidade | Campos ou relações essenciais | Regras |
| --- | --- | --- |
| `inventory_locations` | tenant, tipo base/veículo/trânsito, unidade ou veículo conforme tipo | Custódia física; um local por base e por veículo na proposta inicial; local de trânsito associado a uma transferência |
| `inventory_balances` | tenant, local, produto, condição cheio/vazio, quantidade física, quantidade reservada, versão | Único por local/produto/condição; saldo consultável e atualizado junto ao histórico |
| `stock_reservations` | tenant, local, produto, condição, quantidade, estado, item de pedido ou item de transferência | Exatamente uma origem de reserva; condição conforme modalidade; quantidade positiva; ativa até consumir ou liberar |
| `inventory_documents` | tenant, tipo, responsável, horários, motivo, documento original de reversão opcional | Documento confirmado imutável; origem de uma movimentação auditável |
| `inventory_movements` | tenant, documento, produto, condição, quantidade, local de origem opcional, destino opcional | Quantidade positiva; pelo menos um local; origem diferente do destino |

`disponível = físico − reservado`. Quantidade em trânsito pertence a um local próprio, sem disponibilidade para novos pedidos. Estados de revisão não tornam mercadoria disponível.

Cada origem operacional possui referência explícita ao documento de estoque: relato de entrega, transferência (saída e recebimento), carga/devolução ou ajuste. Não depender apenas de texto `tipo + id` sem integridade referencial.

Regras de integridade:

- `físico >= 0`, `reservado >= 0`, `reservado <= físico` nos locais operacionais.
- Movimentos confirmados e saldos devem ser atualizados na mesma transação.
- Reservas não alteram a carga física. A modalidade Carga consome cheio reservado e registra o vazio efetivamente recebido; venda completa consome cheio sem retorno; venda do recipiente vazio consome vazio. A modalidade e a expectativa ficam registradas no item de pedido.
- Uma carga da base ao veículo diminui um saldo e aumenta o outro; não é nova entrada global.
- Entrada externa possui origem ausente; entrega ao cliente possui destino ausente. Tipo de documento controla quais combinações são permitidas e exige justificativa quando aplicável.
- Correção gera documento compensatório, preservando o original e validando a disponibilidade atual. Reverter não autoriza saldo negativo.
- Somas entre tabelas, como reservas ativas e saldo reservado, precisam de fluxo transacional e verificações de reconciliação; um `CHECK` simples não garante consistência entre várias linhas.

Os procedimentos de entrada de mercadoria e perdas/danos ainda precisam de definição. As três modalidades de venda já foram acordadas; sua implementação em estoque, pedidos e conferência segue esta estrutura.

## 7. Transferências, cargas e devoluções

| Entidade | Campos ou relações essenciais | Regras |
| --- | --- | --- |
| `stock_transfers` | tenant, origem, destino, local de trânsito, turnos envolvidos, encontro, estado, documentos de saída/recebimento | Mesma empresa e mesma unidade, conforme decisão do piloto |
| `stock_transfer_items` | tenant, transferência, item, quantidade proposta, despachada e recebida | Diferenças exigem reconciliação; quantidades positivas nos movimentos efetivos |
| `transfer_confirmations` | tenant, transferência, participante, etapa, operação única, horários, dados confirmados | Confirmação da origem e do destino preservadas separadamente |
| `shift_stock_operations` | tenant, turno, carga/devolução, documento de estoque, responsável e confirmação | Vincula a movimentação da base ao turno que recebe ou devolve |

Fluxo proposto da transferência: proposta/reservada → saída confirmada → em trânsito → recebida. Estados adicionais: cancelada antes da saída e divergente.

1. Comprometer somente saldo disponível na origem.
2. Confirmar a saída: consumir a reserva e mover origem → trânsito, atomicamente.
3. Confirmar o recebimento: mover trânsito → destino após validar as confirmações.
4. Manter diferenças em trânsito até contagem, devolução ou ajuste autorizado.

Vazios podem ser transferidos no sentido contrário, com seus próprios itens e movimentos. Transferência entregue ao servidor fora de ordem espera a confirmação causal faltante, sem recriar estoque. Transferência espontânea entre dois aparelhos totalmente offline continua pendente de desenho funcional.

## 8. Conta do cliente e recebimentos

| Entidade | Campos ou relações essenciais | Regras |
| --- | --- | --- |
| `customer_charges` | tenant, cliente, pedido, valor original, vencimento opcional, momento | Proposta: obrigação financeira criada ao consolidar a entrega, uma por pedido |
| `charge_adjustments` | tenant, cobrança, valor assinado, motivo, autorizador, origem | Desconto/cancelamento/devolução depois da emissão; não apaga a obrigação original |
| `payment_receipts` | tenant, cliente, valor, forma, coletor, turno opcional, datas, operação de origem | Dinheiro efetivamente recebido; não aciona plataforma financeira |
| `payment_allocations` | tenant, recebimento, cobrança, valor | Distribui um recebimento por um ou mais pedidos do mesmo cliente |
| `receipt_reversals` | tenant, recebimento, valor, motivo, autorizador | Proposta inicial: reversão integral, anulando as alocações ativas na mesma transação |

Para cobrança entregue e consolidada:

`saldo = valor original + ajustes − alocações ativas de recebimentos não revertidos`.

- Pedido não entregue pode mostrar valor a receber previsto, mas não deve somar em duplicidade ao extrato de dívidas consolidadas.
- R$ 150 de cobrança e R$ 100 recebidos/alocados resultam em saldo de R$ 50. Novo recebimento de R$ 50 quita a cobrança.
- Total alocado não excede o recebimento; uma cobrança não recebe alocação superior ao saldo; relações devem ser da mesma empresa e cliente.
- Alocações, ajustes e reversões concorrentes bloqueiam as cobranças/recebimentos envolvidos em ordem consistente e revalidam saldos antes de confirmar. Restrições por linha isoladamente não impedem duas quitações simultâneas de excederem o saldo.
- Sem crédito antecipado na V1: recebimento confirmado deve ficar integralmente alocado. Não armazenar excesso como crédito implicitamente.
- Saldo do cliente e situação de pagamento são calculados. Eventual projeção para consulta deve ser reconciliável, nunca outro lançamento financeiro independente.
- O relato offline conserva o valor informado antes da consolidação. Se houver conflito, exibir na central como recebimento relatado em revisão; não somar como caixa confirmado nem exigir que o entregador lance o valor novamente.
- Divergência no pagamento posterior gera ocorrência; não falsifica pagamento integral nem descarta o relato da entrega.

## 9. Localização e comunicação

| Entidade | Campos ou relações essenciais | Regras |
| --- | --- | --- |
| `devices` | tenant, vínculo, instalação, situação, última comunicação | Cadastro de instalação autorizada; identificador não é credencial |
| `shift_location_latest` | tenant, turno, dispositivo, coordenadas, precisão, sequência, capturada em, recebida em | Uma posição atual por turno; ponto antigo sincronizado depois não substitui o atual |
| `location_samples` | tenant, turno, identificador do ponto, sequência, coordenadas, precisão e horários | Proposta opcional de histórico com retenção limitada, caso necessário para a operação |

Não depender de localização para permitir registro offline da entrega. A central mostra atualização e precisão conhecidas. Política de retenção, frequência de envio, economia de bateria e eventual PostGIS serão decididas na implementação técnica.

## 10. Sincronização e eventos confiáveis

| Entidade | Campos ou relações essenciais | Regras |
| --- | --- | --- |
| `sync_operations` | tenant, operação UUID, dispositivo, vínculo, turno, tipo, versão do payload, referência causal, versão esperada, conteúdo, hash, situação e resultado | Único por `(tenant_id, operation_id)`; conteúdo repetido difere de conflito de negócio |
| `sync_conflicts` | tenant, operação, motivo, responsável, resolução, horários | Preserva o relato e explica como os efeitos foram ou serão consolidados |
| `device_sync_cursors` | tenant, dispositivo, vínculo, posição confirmada | Cursor limitado ao contexto autorizado, sem ser credencial de acesso |
| `outbox_events` | tenant, evento, tipo, agregado, versão, conteúdo mínimo, publicação | Gravado na transação do negócio; publicado depois; consumidor tolera repetição |
| `audit_events` | tenant, ator, ação, referência, motivo, correlação, horários | Auditoria; sem senhas, tokens ou payloads pessoais completos indiscriminadamente |

Distinção: `sync_operations` recebe fatos e comandos do celular; `outbox_events` entrega atualizações confirmadas da API aos clientes e tarefas internas. SignalR não é fila de sincronização offline.

No SQLite, manter snapshots autorizados e uma fila local persistente. Gravar atualização local e operação pendente na mesma transação. Dados necessários: atribuições e revisões, pedidos, carga conhecida, permissões aplicáveis, dispositivo/turno, fila e confirmações do servidor. Não copiar a base inteira do tenant.

## 11. Comercial da plataforma

| Entidade | Campos ou relações essenciais | Regras |
| --- | --- | --- |
| `plans` / `modules` | código, nome, situação, recursos | Catálogo global gerido pela plataforma |
| `plan_modules` | plano, módulo | Composição comercial; não depende de recursos operacionais de uma empresa |
| `subscriptions` | tenant, plano, valor contratado, moeda, periodicidade, teste, situação comercial, datas, IDs externos opcionais | Gestão manual na V1; preservar condições contratadas |
| `subscription_modules` | tenant, assinatura, módulo, valor contratado, habilitação, vigência | Adicionais por empresa, incluindo agente de WhatsApp futuro |
| `subscription_events` | tenant, assinatura, origem manual/externa, autor, alterações, horários | Histórico e preparação para provedor futuro |

Proposta: uma assinatura comercial corrente por empresa; histórico preservado. Situação comercial da assinatura, habilitação dos módulos e acesso efetivo são conceitos relacionados, mas não um único campo. O módulo WhatsApp pode existir desabilitado no catálogo, sem implementação do agente na V1.

Cobranças externas e eventos do provedor entram quando a integração existir. Não misturar essas tabelas com `customer_charges`, que pertencem ao distribuidor e aos seus consumidores.

## 12. Relacionamentos principais

Diagrama resumido: omite tabelas filhas e relações de auditoria para manter a leitura.

```mermaid
erDiagram
    TENANT ||--o{ UNIT : possui
    TENANT ||--o{ MEMBERSHIP : autoriza
    USER ||--o{ MEMBERSHIP : participa
    TENANT ||--o{ CUSTOMER : cadastra
    UNIT ||--o{ VEHICLE : opera
    VEHICLE ||--o{ SHIFT : utiliza
    MEMBERSHIP ||--o{ SHIFT : assume
    CUSTOMER ||--o{ ORDER : solicita
    UNIT ||--o{ ORDER : recebe
    ORDER ||--|{ ORDER_ITEM : contem
    ORDER ||--o{ ASSIGNMENT : historico
    SHIFT ||--o{ ASSIGNMENT : atende
    ASSIGNMENT ||--o{ DELIVERY_REPORT : registra
    STOCK_ITEM ||--o{ INVENTORY_BALANCE : contabiliza
    INVENTORY_LOCATION ||--o{ INVENTORY_BALANCE : guarda
    INVENTORY_LOCATION ||--o{ RESERVATION : compromete
    ORDER ||--o| CUSTOMER_CHARGE : gera
    CUSTOMER_CHARGE ||--o{ PAYMENT_ALLOCATION : recebe
    PAYMENT_RECEIPT ||--|{ PAYMENT_ALLOCATION : distribui
    TENANT ||--o{ SUBSCRIPTION : contrata
```

## 13. Restrições e índices prioritários

- Chave candidata `(tenant_id, id)` nas entidades operacionais para FKs compostas.
- Índices de busca iniciados pelo tenant onde adequado: pedidos por unidade/estado/data, cliente/telefone, estoque/local/item, turno/entregador, recebimentos/cliente/data.
- Unicidade de placa normalizada por empresa, código de item por empresa, número do pedido por empresa e operação de sincronização por empresa.
- Índices únicos parciais para atribuição ativa por pedido, turno ativo por veículo na empresa, turno ativo por identidade global do entregador em todo o sistema e assinatura corrente.
- FKs e validações que preservem não só o tenant, mas o cliente da cobrança/alocação, o pedido do relato e o veículo do turno.
- Relações financeiras e de estoque usam exclusão restrita; inativar cadastros referenciados.
- Conteúdo opcional ou de auditoria pode usar `jsonb`; dinheiro, saldos, vínculos e estados essenciais permanecem em colunas explícitas.
- Proposta: Row-Level Security nas tabelas operacionais antes do piloto, com credencial da aplicação não proprietária e sem `BYPASSRLS`. Contexto limitado à transação e validado pelo servidor; ausência de contexto nega acesso. Credenciais de migração são separadas.

## 14. Pontos que ainda exigem definição

- Preço por unidade, taxa de entrega, descontos e venda sem troca de recipiente.
- Vencimento das contas, tratamento de devolução com valor já pago e autorização de ajustes.
- Repasses espontâneos totalmente offline. Transferências entre unidades ficam fora do piloto e dependem de uma evolução com controle dos recipientes vazios.
- Passagem de carga entre entregadores e critérios de fechamento.
- Prazo de autorização local e procedimento para aparelho perdido, bloqueado ou substituído.
- Regra de retenção de localização, auditoria e registros de sincronização.

## 15. Referências técnicas

- [Multitenancy no EF Core](https://learn.microsoft.com/en-us/ef/core/miscellaneous/multitenancy): filtro por tenant como auxílio às consultas; o projeto acrescenta validação de escrita, restrições e isolamento no banco.
- [Constraints no PostgreSQL](https://www.postgresql.org/docs/current/ddl-constraints.html): chaves, referências e validações usadas no desenho de integridade.
- [Row-Level Security](https://www.postgresql.org/docs/current/ddl-rowsecurity.html): políticas e papéis que podem contorná-las precisam ser considerados na configuração.
