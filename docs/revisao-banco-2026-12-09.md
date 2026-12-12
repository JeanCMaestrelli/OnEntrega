# Revisão de Índices e Constraints — 09/12/2026

## Escopo e Diagnóstico

A revisão cruzou `AppDbContext`, migrations, consultas dos endpoints e o catálogo do PostgreSQL 18.7. Foram examinados pedidos, viagens, carga, estoque, pagamentos, recipientes, posições e os relacionamentos de acesso. A base local foi inicialmente consultada em modo somente de leitura; os ensaios de mudança e os planos de execução usaram bancos separados.

O esquema inicial tinha 137 índices, 70 chaves estrangeiras e 38 checks. Todas as FKs possuíam prefixo B-tree de apoio, sem índices inválidos, constraints não validadas ou índices de definição idêntica. As 28 tabelas com escopo de empresa mantinham RLS habilitado e forçado. As PKs, chaves alternativas e FKs compostas que separam empresas e filiais foram preservadas.

Foram mantidas as unicidades de celular de acesso, placa/código/número por empresa, operação idempotente, endereço principal e turno ativo. O índice único de entregador ativo é global por identidade de usuário, conforme a regra de um turno por pessoa; ele não deve receber `tenant_id` apenas para uniformizar os índices. Telefones de clientes continuam podendo se repetir.

## Histórico de Viagens Concluídas

Foi acrescentado `ix_dispatches_shift_delivered`, em `(tenant_id, shift_id, delivered_at, id) WHERE status = 'delivered'`. Ele atende à seção **Concluídos** do app, que consulta o próprio turno e ordena por entrega/ID decrescentes. O PostgreSQL pode ler o B-tree no sentido inverso; não é necessário outro índice com as mesmas colunas descendentes. Referência: [índices e ordenação](https://www.postgresql.org/docs/18/indexes-ordering.html).

O índice ativo existente, `ix_dispatches_shift_assigned`, atende à fila de atribuídos/em entrega. O índice por situação dos pedidos e os índices parciais de turnos ativos já foram aproveitados pelas consultas do mapa. Não foram acrescentados índices equivalentes nem removidos índices apenas por terem poucas leituras na pequena base local. Referências: [índices multicoluna](https://www.postgresql.org/docs/18/indexes-multicolumn.html) e [índices parciais](https://www.postgresql.org/docs/18/indexes-partial.html).

### Ensaio com Dados Sintéticos

Foram criadas duas empresas fictícias, 60.002 turnos, 40 mil pedidos e 40 mil viagens em banco isolado com o esquema anterior. A massa testa os caminhos de consulta e seus filtros; não representa a execução de 40 mil entregas pela API. As constraints e os triggers existentes foram preservados. Os planos foram executados com `onentrega_app`, RLS ativo e contexto transacional de uma empresa.

| Consulta | Antes | Depois | Buffers antes → depois |
| --- | ---: | ---: | ---: |
| Primeira página de 20 viagens concluídas do turno | 9,264 ms | 0,144 ms | 1.617 → 5 |

Antes, a consulta lia 20 mil viagens do turno, filtrava 19.980 concluídas e as ordenava para retornar 20. Depois, o índice parcial permitiu buscar as 20 na ordem de entrega, sem essa ordenação. São execuções locais ilustrativas, sem percentis, teste de saturação ou promessa de latência de produção. Os arquivos de reprodução e os planos ficam em `work/database-review-2026-12-09/benchmark.sql` e `benchmark.log`.

As consultas simples dos pedidos ativos do mapa, entregadores ativos e fila ativa já acessaram índices, com 8, 2 e 3 buffers, respectivamente. Esses planos avaliam a seleção principal; os totais não representam o custo completo dos endpoints e suas projeções relacionadas.

## Integridade dos Valores Monetários

Foi reproduzida uma brecha dos checks positivos: no PostgreSQL, `NaN` do tipo `numeric` é maior que números normais, portanto `preço > 0` não basta para recusá-lo. As três tentativas de gravação direta de preços inválidos passaram antes do reforço. Nenhum `NaN` foi encontrado nas seis tabelas monetárias da base local. A API já usa `decimal` e não aceita esse valor; o reforço protege também gravações SQL e futuras importações. Referência: [tipos numéricos do PostgreSQL](https://www.postgresql.org/docs/18/datatype-numeric.html).

A migration acrescenta seis checks explícitos:

| Tabela | Colunas protegidas |
| --- | --- |
| `catalog_products` | `exchange_price`, `full_container_price`, `empty_container_price` |
| `orders` | `total` |
| `order_items` | `unit_price`, `line_total` |
| `order_dispatches` | `delivered_amount`, `paid_amount` |
| `order_dispatch_items` | `unit_price` |
| `order_payments` | `amount` |

As regras existentes de valor positivo, zero, preço opcional e pagamento parcial não mudaram. Os campos continuam `numeric(12,2)`, cujo limite de precisão já recusa infinitos. Os novos checks recusam `NaN`, inclusive quando ele satisfaria as comparações antigas. A migration não converte nem corrige valores inválidos silenciosamente: falha caso existam registros incompatíveis.

## GPS e Custo de Gravação

Latitude, longitude, precisão e horários de GPS não fazem parte de índices. As consultas de posição por turno já usam sua chave, e a seleção de entregadores ativos usa índices existentes. Isso preserva a possibilidade de atualizações HOT quando houver espaço na página; não é uma garantia de que toda gravação de GPS será HOT. Não foram alterados intervalos, persistência, autenticação, autovacuum ou parâmetros globais. Referência: [Heap-Only Tuples](https://www.postgresql.org/docs/18/storage-hot.html).

O script `scripts/sql/review-database.sql` passou a conferir constraints não aplicadas, índices exatamente repetidos, contagens de valores monetários não finitos e estatísticas de atualizações HOT, além dos checks anteriores. Ele não retorna os registros de clientes ou credenciais.

## Migration e Preservação dos Dados

Migration: `20261209193219_OperationIndexIntegrityReview`. São um índice parcial e seis checks adicionais, com caminho de retorno. Não há remoção de registros, alteração de precisão, desativação de RLS ou mudança de chaves existentes.

Antes da aplicação foi salvo `work/database-review-2026-12-09/before-migration.dump` em formato custom PostgreSQL. O backup foi restaurado em outro banco, a migration foi aplicada nessa cópia e as contagens/hashes agregados das 35 tabelas de dados permaneceram iguais. `__EFMigrationsHistory` foi excluída da comparação porque recebe o novo registro. A auditoria da cópia migrada não encontrou índices ou constraints inválidos.

O teste de rollback antigo revelou que o papel temporário dos testes não recebia privilégios nas tabelas recriadas por migrations posteriores. `AccessFixture` agora configura privilégios padrão no próprio banco descartável, como o ambiente local já faz em `infra/postgres/init-app-role.sh`. Isso não concede propriedade, superusuário ou desvio de RLS ao papel de execução.

Depois do ensaio, foi salva também a cópia `before-local-apply.dump`. A migration foi aplicada na base local com a API brevemente parada, e a comparação agregada confirmou as mesmas contagens e hashes nas 35 tabelas de dados. O estado final possui 138 índices, 70 FKs e 44 checks, com as mesmas 28 tabelas sob RLS forçado e nenhuma constraint inválida/não aplicada. A API foi reiniciada e verificada em `/health/live`; a central continuou disponível.

## Validação

Foram aprovados 93 cenários distintos de integração selecionados para esta revisão, incluindo catálogo, estoque, carga, recipientes, turnos, pedidos, atribuição/entrega, mapa/rotas e isolamento entre empresas. As três gravações de preços `NaN` são agora recusadas pelo banco. Os dez testes de banco/migration foram reaprovados após o ajuste dos privilégios temporários, incluindo rollback e reaplicação com preservação dos pedidos e histórico. O modelo EF não possui mudanças pendentes em relação à migration.

Os logs, planos, verificações agregadas e backups ficam em `work/database-review-2026-12-09/`, fora do Git. Os bancos de benchmark e de restauração são descartados após a conferência; o código e o backup permanecem disponíveis para revisão e recuperação.

## Limites de Implantação

Esta revisão verifica integridade e caminhos de acesso; não mede a capacidade máxima de empresas/entregadores simultâneos. O histórico por offset e as contagens continuam sujeitos ao volume real de cada empresa. A migration é transacional e a criação/validação pode bloquear gravações brevemente; para uma base de produção grande, planejar a implantação e avaliar índice concorrente/validação em etapas. O backup local contém dados privados e permanece fora do Git.
