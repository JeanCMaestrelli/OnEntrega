# OnEntrega — Arquitetura inicial do backend

Data: 19/11/2026. Estado: desenho técnico com primeira etapa de acesso implementada. Consulte o [estado da implementação](desenvolvimento.md) para distinguir o código existente dos módulos planejados.

Documentos relacionados: [escopo funcional](especificacao-v1.md) e [modelo de dados](modelo-dados-v1.md).

## 1. Organização geral

Stack confirmada: ASP.NET Core/C#, PostgreSQL, Vue e Flutter. Propostas de implementação: Entity Framework Core com Npgsql, Vue 3/TypeScript, SignalR e SQLite no aplicativo.

Começar com um backend único, organizado por módulos. Pedidos, estoque e recebimentos compartilham o PostgreSQL e podem participar da mesma transação. Não criar microsserviços para essa primeira operação.

```mermaid
flowchart LR
    WEB[Central web Vue] -->|HTTPS REST| API[API ASP.NET Core]
    MOBILE[Aplicativo Flutter] -->|HTTPS REST e sincronização| API
    MOBILE <-->|Leitura e fila local| LOCAL[(SQLite)]
    API --> APP[Casos de uso em C#]
    APP --> DB[(PostgreSQL)]
    APP -->|Na mesma transação| OUTBOX[Eventos persistidos]
    OUTBOX --> PUBLISH[Publicador em segundo plano]
    PUBLISH -->|SignalR| WEB
```

O diagrama representa comunicação lógica; os eventos persistidos ficam no próprio PostgreSQL. O publicador pode começar hospedado no processo da API. Ele só publica fatos confirmados, sem substituir a sincronização móvel ou a consulta ao estado atual.

## 2. Estrutura sugerida do repositório

Organização de referência; os projetos do backend já foram criados. Pastas dos módulos futuros e aplicativos serão acrescentadas conforme a implementação:

```text
OnEntrega/
  docs/
  src/
    backend/
      OnEntrega.sln
      OnEntrega.Api/
        Endpoints/
        Authentication/
        Tenancy/
        Realtime/
        BackgroundServices/
      OnEntrega.Application/
        Access/
        Platform/
        Customers/
        Catalog/
        Fleet/
        Operations/
        Orders/
        Inventory/
        Receivables/
        Synchronization/
        Abstractions/
      OnEntrega.Domain/
        Access/
        Customers/
        Catalog/
        Fleet/
        Operations/
        Orders/
        Inventory/
        Receivables/
        Platform/
        Common/
      OnEntrega.Infrastructure/
        Persistence/
          Configurations/
          Migrations/
        Authentication/
        Outbox/
        Maps/
      OnEntrega.Contracts/
        V1/
    web/
    mobile/
  tests/
    OnEntrega.Domain.Tests/
    OnEntrega.IntegrationTests/
```

Dependências: Domain não depende de infraestrutura; Application depende de Domain; Infrastructure implementa persistência e integrações; Api compõe os serviços. Contracts descreve entradas/saídas sem expor entidades do EF.

Não criar um projeto por entidade, um repositório genérico para cada tabela ou um barramento externo só para atender essa estrutura. A separação deve preservar as regras sem multiplicar componentes.

O contrato HTTP, documentado com OpenAPI, conecta C#, TypeScript e Dart. Compartilhar contratos não significa compartilhar os mesmos binários entre linguagens.

## 3. Limites dos módulos

| Módulo | Responsabilidade |
| --- | --- |
| Access | Identidades, vínculos, unidades autorizadas e permissões |
| Platform | Empresas, planos, assinaturas, módulos e liberação manual |
| Customers | Cadastro, endereços e permissão de pagamento posterior |
| Catalog | Cadastro único de produtos e preços por modalidade; cheio/vazio são condições físicas |
| Fleet | Veículos, placas e configuração de capacidade |
| Operations | Turnos, carga, localização e conferência de fechamento |
| Orders | Pedidos, atribuições, relatos e conclusão da entrega |
| Inventory | Saldos, reservas, documentos e transferências |
| Receivables | Obrigações dos clientes, recebimentos, alocações e reversões |
| Synchronization | Operações móveis, deduplicação, versões e reconciliação |

Um caso de uso pode coordenar módulos na mesma transação. Exemplo: concluir entrega coordena Orders, Inventory e Receivables. Não duplicar as mesmas regras em endpoints online e offline.

## 4. Acesso e contexto de empresa

Fluxo por operação:

1. Autenticar a identidade ou integração autorizada.
2. Resolver a empresa ativa e verificar vínculo e situação de acesso.
3. Verificar a unidade, a permissão e, no aplicativo, a atribuição/turno/dispositivo.
4. Iniciar transação quando acessar dados protegidos por contexto transacional.
5. Definir o tenant no contexto do banco apenas após a validação do servidor.
6. Executar o caso de uso, persistir e finalizar a transação.

O cliente pode solicitar um tenant, mas não pode defini-lo como confiável. Ausência de contexto não significa “todas as empresas”. Nem consulta por UUID, endpoint de sincronização, tarefa em segundo plano ou grupo SignalR pode escapar dessas verificações.

A plataforma provisiona a empresa e o administrador inicial. A criação dos demais funcionários é um caso de uso de Access executado pelo administrador da empresa na central, com permissão de gestão e escopo de todas as unidades. Identidade, senha com hash e vínculo/perfil/unidades são persistidos na mesma transação. Uma conta global existente nunca tem seus dados ou senha substituídos por essa criação; o vínculo de uma conta existente é uma operação explícita separada. Criar um administrador da empresa não concede privilégios de plataforma.

Proposta de defesa em camadas:

- Filtros globais do EF para reduzir omissões nas consultas.
- Validação de escritas e FKs compostas com tenant.
- RLS para restringir o acesso no PostgreSQL, com papel operacional de privilégios limitados.
- Testes de isolamento em endpoints, SQL direto, eventos, tarefas e reconexão.

Npgsql reutiliza conexões. O contexto da empresa deve ser definido por transação, sem deixar uma configuração de sessão vazar para outra requisição. Começar sem pooling de DbContext até haver justificativa e testes para reuso seguro.

Migrações usam credencial separada. Administração comercial não recebe acesso operacional irrestrito; rotinas administrativas usam permissões específicas. Workers processam cada tenant sob contexto autorizado, sem desabilitar indiscriminadamente o isolamento.

Autenticação concreta ainda será escolhida. Proposta: web e API na mesma origem, sessão web em cookie protegido com defesa contra CSRF; aplicativo com tokens apropriados e renovação segura. Não guardar credenciais do banco no Flutter/Vue nem tokens de sessão web indiscriminadamente no localStorage.

## 5. Concorrência e transações

### Abrir e encerrar um turno operacional

No piloto, garantir atomicamente uma única jornada ativa por identidade global do entregador, entre todas as empresas e filiais. A abertura exige conexão, vínculo/perfil e unidade autorizados, além de veículo da filial. A restrição global no banco deve impedir que duas requisições simultâneas abram jornadas em empresas distintas; consultar apenas os turnos visíveis sob o tenant atual não basta. Manter o isolamento e não revelar dados operacionais da outra empresa ao informar indisponibilidade.

Jornadas em fechamento ou com pendências mantêm a exclusividade. Sair da sessão, trocar a empresa na interface ou perder comunicação não libera a jornada. O encerramento definitivo, com entregas resolvidas, carga conferida e pendências de sincronização/conferência tratadas, libera a identidade na mesma transação que conclui o fechamento. Atribuições e sugestões usam apenas a empresa/filial da jornada ativa. Essa regra está acordada para implementação futura no módulo Operations.

### Atribuir um pedido

1. Verificar permissão, versão e estado do pedido; obter exclusividade sobre sua atribuição.
2. Bloquear as linhas de saldo dos itens envolvidos em ordem determinística.
3. Recalcular disponibilidade e validar todos os produtos e compromissos.
4. Criar atribuição e reservas; atualizar quantidades reservadas.
5. Incrementar a versão e gravar evento na outbox.
6. Confirmar tudo junto. Se qualquer item faltar, não atribuir nem reservar parcialmente.

`SELECT ... FOR UPDATE` é uma opção para saldos existentes; atualizações condicionais também podem ser usadas. Criação concorrente de saldo ainda inexistente deve ser protegida por unicidade e tratamento de conflito. Nunca tratar “não encontrei a linha” como exclusividade adquirida.

Versão otimista resolve edições concorrentes. Ela não substitui a proteção do último produto disponível quando dois pedidos diferentes disputam o mesmo saldo. Tratar deadlocks/transações repetidas com tentativas limitadas e a mesma identificação de operação.

### Consolidar uma entrega

Dentro de uma transação:

1. Obter a operação única e validar atribuição, revisão e contexto.
2. Verificar se o relato já foi aplicado.
3. Validar produtos, quantidades, vazios, valores e autorização de pagamento posterior.
4. Consumir reservas, registrar movimentos e atualizar saldos.
5. Concluir pedido, criar obrigação e registrar/alocar recebimentos.
6. Gravar auditoria, resultado da operação e outbox.
7. Confirmar e somente depois responder como aplicado.

Com conflito de negócio, preservar o relato e marcar revisão, sem confirmar parcialmente os efeitos. A central deve enxergar os valores e produtos relatados, separados dos consolidados. A reconciliação usa o mesmo relato e gera efeitos uma única vez.

Quando a única divergência for uma autorização de crédito, o fluxo deverá oferecer resolução explícita; não apagar a entrega nem fingir recebimento integral. O sistema registra o fato relatado enquanto o usuário autorizado resolve a pendência.

Chamadas a mapas, envio de notificações e publicação de eventos ocorrem fora da transação de estoque. Falha ao notificar não desfaz uma entrega confirmada.

### Transferir produtos

Reservar na origem; ao confirmar saída, mover para trânsito; ao validar recebimento, mover do trânsito ao destino. Cada etapa é transacional e repetível com a mesma identificação sem novo efeito. Divergências permanecem rastreáveis, sem liberar mercadoria inexistente.

No piloto, validar no servidor a mesma empresa e filial para origem, destino, turnos e veículos, incluindo cargas e devoluções de recipientes cheios/vazios. A mesma regra vale para registros sincronizados do aplicativo. O acesso a várias unidades não habilita movimentações entre filiais; esse compartilhamento fica para uma evolução futura.

## 6. Contrato de sincronização móvel

Contrato inicial proposto, a detalhar em OpenAPI:

```json
{
  "operationId": "uuid",
  "deviceId": "uuid",
  "shiftId": "uuid",
  "type": "delivery.recorded",
  "schemaVersion": 1,
  "assignmentId": "uuid",
  "expectedAssignmentVersion": 3,
  "dependsOnOperationId": null,
  "occurredAtDevice": "2026-11-19T14:30:00Z",
  "payload": {}
}
```

Exemplo estrutural; o `payload` real terá campos tipados por operação. `tenant_id`, ator e permissões efetivos vêm do contexto autenticado. Campos de instalação e turno recebidos são validados, não aceitos como autorização.

O servidor responde por operação com identificação, situação (`applied`, `pending_dependency`, `requires_review` ou `rejected`), horário de recepção, código de resultado e versões atualizadas pertinentes.

- `applied`: efeitos persistidos e confirmação disponível para consulta/reenvio.
- `pending_dependency`: falta evento anterior; não produzir efeitos fora de ordem.
- `requires_review`: relato conservado, conflito de negócio visível à central.
- `rejected`: requisição inválida ou sem contexto autorizado; o aparelho preserva seu registro para correção/recuperação segura. Não importar dados sensíveis de ator não autenticado.

Mesma operação + mesmo conteúdo retorna seu resultado atual, sem repetir efeitos. Mesma identificação + conteúdo diferente é rejeitada como reutilização indevida. Uma operação recebida e ainda não aplicada pode mudar de situação depois; a consulta retorna o estado atual.

Processar cada operação como unidade, sem prometer atomicidade de um lote inteiro. Dependências podem atravessar lotes; não ordenar apenas pelo relógio do aparelho. Erros temporários permitem reenvio. Erros de autorização exigem renovar acesso ou seguir procedimento de recuperação, sem loop infinito.

### Fila local e recuperação

1. Na confirmação pelo entregador, gravar o relato e a ação na fila SQLite em uma transação local.
2. Mostrar registro salvo e sincronização pendente somente após persistência local bem-sucedida.
3. Tentar envio ao reconectar, ao retornar ao aplicativo e por ação manual.
4. Manter identificação e conteúdo nos reenvios; remover da fila de envio apenas após confirmação persistida, conservando histórico local necessário.
5. Conflitos deixam de ser reenvios automáticos sem fim e passam a pendências acompanháveis.

Definir duração de autorização local antes do aplicativo. Expiração de sessão não apaga dados; disponibilidade para novas ações e validade da autorização offline são decisões separadas. Troca de conta isola os dados e não transfere a fila a outro tenant.

O primeiro acesso e recebimento de tarefas exigem conexão. Não garantir execução imediata com aplicativo suspenso ou encerrado; sincronizar quando o sistema permitir e ao reabrir. Navegação offline não está incluída só porque o registro de entrega funciona offline.

### Atualizações do servidor para o celular

Enviar snapshots limitados às tarefas e carga autorizadas. Usar versões e cursor para mudanças, incluindo remoções, cancelamentos solicitados e alteração de permissão. Cursor expirado exige novo snapshot, mantendo operações locais pendentes.

O cursor deve apontar para um fluxo durável com ordem que respeite a publicação após commit. Não usar simplesmente `updated_at > ultima_consulta` nem sequência alocada antes do commit como garantia de que todas as mudanças foram observadas. Na primeira implementação, snapshots completos do pequeno conjunto de tarefas ativas podem simplificar a leitura sem perder o controle de versões.

Fechamento definitivo exige fila vazia confirmada pelo aparelho autorizado e ausência de conflitos conhecidos. Celular sem comunicação não permite presumir ausência de operações locais. Perda do aparelho exige procedimento de reconciliação manual, ainda a detalhar.

## 7. Rotas de API propostas

Prefixo ilustrativo: `/api/v1`. Todas as rotas operacionais aplicam tenant e permissões no servidor.

| Grupo | Exemplos | Observações |
| --- | --- | --- |
| Contexto | `GET /me`, `GET /me/units` | Vínculo e unidades autorizadas |
| Plataforma | `POST /platform/tenants`, `PATCH /platform/tenants/{id}/subscription` | Administração comercial separada; alterações auditadas |
| Clientes | `GET/POST /customers`, `POST /customers/{id}/credit-policy-changes` | Busca paginada; permissão de crédito explícita |
| Catálogo | `GET/POST /products`, `GET/PUT /products/{id}` | Cadastro único, preços independentes por modalidade e versão; cheio/vazio são condições do futuro estoque |
| Frota | `GET/POST /vehicles` | Nome e placa; vínculos não concedem acesso por si só |
| Turnos | `POST /shifts`, `POST /shifts/{id}/close-requests` | Fechamento é processo com conferência |
| Pedidos | `GET/POST /orders`, `GET /orders/{id}` | Endereço e preços preservados no pedido |
| Distribuição | `GET /orders/{id}/candidates`, `POST /orders/{id}/assignments` | Sugestão não reserva; confirmação revalida e reserva |
| Interrupção | `POST /orders/{id}/interruption-requests` | Não liberar reserva de tarefa aceita sem confirmação |
| Estoque | `GET /inventory/balances`, `GET /inventory/balances/{productId}`, `GET/POST /inventory/movements` | Base por filial, histórico imutável e comando com versão/operationId; cargas de veículos em etapa futura |
| Transferências | `POST /stock-transfers`, `GET /stock-transfers/{id}` | Confirmações móveis passam pelo fluxo idempotente |
| Financeiro | `GET /customers/{id}/statement`, `POST /payment-receipts`, `POST /payment-receipts/{id}/reversals` | Mesmas regras e identificação de operação para evitar duplicidade |
| Móvel | `GET /mobile/snapshot`, `POST /mobile/operations`, `GET /mobile/operations/{id}` | Relatos de aceite, entrega, ocorrências e confirmações com tipo explícito |
| Localização | `POST /mobile/location-samples` | Pontos únicos, autorização e limites próprios |

Proposta: comandos mutáveis relevantes aceitam identificação única de operação; edições aceitam versão esperada. Erros retornam código estável e mensagem em português na interface. Conflitos recuperáveis são diferenciados de falhas de autenticação, validação e indisponibilidade.

Não prometer valor ou elegibilidade sem revalidar no comando: um candidato pode ficar sem estoque entre a consulta e o clique do atendente.

O mesmo cuidado vale para uma tarefa enviada cuja recepção/aceite ainda não foi sincronizada: pode haver execução local. Ausência de confirmação no servidor não autoriza liberar sua reserva ou atribuí-la a outro entregador sem resolver a interrupção.

## 8. Tempo real e sugestão de entregador

- Grupos SignalR são definidos pelo servidor a partir da empresa e das unidades autorizadas. O navegador não escolhe grupos de outros tenants.
- Eventos contêm identificação, versão e dados mínimos. A central busca estado atualizado quando necessário.
- Reconexão e lacunas levam à consulta de estado, não à suposição de que todos os eventos foram recebidos.
- Persistir última localização antes de apresentá-la como atual; sequência e turno impedem que envio antigo sobrescreva posição mais recente.
- Listar e filtrar entregadores dentro da filial em operação. Candidatos devem ter turno e veículo da mesma filial do pedido, estoque e disponibilidade; calcular tempo estimado via provedor de rotas quando definido. Atribuição manual deve repetir a validação de filial no servidor.
- Sem rota disponível, indicar limitação e permitir decisão manual, sem rotular distância em linha reta como tempo de chegada.

## 9. Implantação e operação propostas

- Inicialmente: API com publicador hospedado, arquivos estáticos da central e PostgreSQL. Vue/API na mesma origem para simplificar autenticação e implantação.
- Separar ambiente local, testes e produção; segredos fora do repositório.
- Escolher versões suportadas e compatíveis de SDK, EF Core, Npgsql, PostgreSQL e extensões antes do bootstrap. Não fixar versões apenas por serem as mais recentes.
- Migrações controladas no deploy, com uma execução por ambiente; não migrar automaticamente por toda instância da API.
- Backup automático e teste de restauração antes do piloto. Banco compartilhado exige procedimento específico para recuperação seletiva de dados de uma empresa.
- Logs estruturados com correlação e tenant autorizado, evitando conteúdo pessoal desnecessário.
- Indicadores iniciais: operações aguardando sincronização/revisão, atraso da outbox, comunicação dos veículos, conflitos de estoque e falhas de autenticação.
- Revalidar assinatura/módulos no servidor. Registros offline anteriores a suspensão exigem recuperação auditada, não descarte nem liberação irrestrita.

Hospedagem, autenticação, mapas, notificações e limites de retenção continuam em aberto. Não introduzir Redis, broker ou cluster sem uma necessidade medida.

## 10. Validação antes do piloto

Testes de integração devem usar PostgreSQL real isolado para transações, índices, FKs e RLS; banco em memória não verifica essas garantias.

- Acesso cruzado entre tenants em leitura, escrita, FKs, notificações e sincronização.
- Reuso de conexão após operações de empresas diferentes, sem vazamento de contexto.
- Dois pedidos disputando a última unidade; reatribuição e transferência concorrentes.
- Entrega reprocessada após resposta perdida, sem dupla cobrança/baixa/recebimento.
- Cancelamento ou mudança de crédito durante desconexão, preservando o relato e a reserva.
- R$ 150 entregues, R$ 100 recebidos, quitação posterior de R$ 50 e reversão auditada.
- Confirmações de transferência duplicadas e recebidas fora de ordem.
- Queda entre commit e publicação: evento continua recuperável na outbox.
- Aplicativo reaberto sem internet preserva pedidos, carga e operações pendentes.
- Android e iPhone reais com tela bloqueada, economia de bateria, navegação aberta e alternância de conexão.
- Celular sem conexão não permite fechamento definitivo baseado apenas na ausência de eventos no servidor.
- Abertura simultânea de jornadas do mesmo usuário global em duas empresas confirma somente uma; fechamento pendente mantém a exclusividade e o erro não expõe dados da outra empresa. Encerramento definitivo libera a próxima abertura.

## 11. Primeira implementação proposta

1. Criar solução .NET, acesso ao PostgreSQL e migrações de empresas/unidades/acesso.
2. Implementar contexto de tenant e testar isolamento antes de cadastrar dados operacionais.
3. Criar clientes, produtos, veículos, turnos e saldos iniciais auditados.
4. Implementar um fluxo completo: pedido → reserva → atribuição → relato de entrega → recebimento.
5. Validar persistência e sincronização desse fluxo em um aplicativo Flutter mínimo e a visão correspondente no Vue.
6. Expandir para transferências, sugestão com localização, fechamento e administração de assinaturas.

O desenho completo permanece como referência. A primeira implementação de empresas, unidades, identidades, vínculos e permissões já possui API executável, migrations e testes. O [guia de desenvolvimento](desenvolvimento.md) documenta o recorte entregue e os próximos módulos.

## 12. Referências técnicas

- [Concorrência no EF Core](https://learn.microsoft.com/en-us/ef/core/saving/concurrency): tokens de versão e tratamento de conflitos, usados para edições concorrentes.
- [Bloqueios no PostgreSQL](https://www.postgresql.org/docs/current/explicit-locking.html): proteção das linhas de saldo e ordenação consistente dos bloqueios.
- [Npgsql e conexões](https://www.npgsql.org/doc/basic-usage.html): reutilização de conexões exige cuidado com estado associado ao tenant.
- [Row-Level Security](https://www.postgresql.org/docs/current/ddl-rowsecurity.html): políticas de acesso adicionais ao contexto da aplicação.
