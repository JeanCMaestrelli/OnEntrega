# Revisão do Banco: Índices, Constraints e JSON — 26/11/2026

## Resultado e Escopo

A revisão cruzou o modelo EF, as consultas dos endpoints e os catálogos do PostgreSQL 18. Foram implementados índices para filas e históricos, estatísticas multicoluna e reforços de integridade. O RLS e as chaves compostas de empresa foram preservados.

A migration é `20261126151318_DatabasePerformanceIntegrity`. O ponto de partida do código é o checkpoint `checkpoint/revisado-2026-11-26`, commit `b64654a`. O novo estado é identificado pela tag `checkpoint/banco-revisado-2026-11-26`.

## Índices e Estatísticas

| Acesso | Alteração |
| --- | --- |
| Pedidos de uma filial por situação, ordenados por data | Índice `(tenant_id, unit_id, status, created_at, id)` |
| Pedidos de um cliente na filial, ordenados por data | Índice `(tenant_id, customer_id, unit_id, created_at, id)` |
| Movimentações de um produto na filial | Índice `(tenant_id, unit_id, product_id, occurred_at, id)` |
| Paginação de clientes por nome e desempate por ID | Substituição de `(tenant_id, name)` por `(tenant_id, name, id)` |
| Paginação de catálogo e produtos na tela de estoque | Índice `(tenant_id, name, id)` em `catalog_products` |
| Endereços e relacionamento do pedido | Chave `(tenant_id, customer_id, id)` e índice correspondente na FK do pedido |

O identificador da empresa permanece na primeira posição dos novos índices operacionais. Os índices antigos de FKs substituídos por prefixos adequados foram removidos na migration. As PKs e chaves alternativas necessárias aos relacionamentos foram preservadas; a presença de ID em mais de uma chave não é, por si só, motivo para removê-las. A ordem das colunas foi escolhida a partir de filtros de igualdade e ordenação das consultas. Referência: [índices multicoluna do PostgreSQL](https://www.postgresql.org/docs/18/indexes-multicolumn.html).

Foi criada `st_orders_scope`, com estatísticas `dependencies` e `mcv` de `tenant_id`, `unit_id`, `customer_id` e `status`. Sem elas, o otimizador subestimava a quantidade de pedidos ao combinar filtros naturalmente relacionados. No cenário com 5.001 pedidos de um cliente, estimava apenas 12 e escolhia ler e ordenar todos; somente criar o índice não resolveu. Com as estatísticas, a estimativa passou a aproximadamente 5.260 e o plano aproveitou a ordem do índice para retornar a primeira página. A migration executa `ANALYZE orders`; a atualização posterior depende das rotinas normais de análise do banco. Referências: [estatísticas do planejador](https://www.postgresql.org/docs/18/planner-stats.html) e [CREATE STATISTICS](https://www.postgresql.org/docs/18/sql-createstatistics.html).

## Medições em Base Sintética

Foi utilizado um banco separado, criado apenas para esta revisão: **20 empresas, 100 mil clientes, 100 mil endereços, 200 mil pedidos e 100 mil movimentações**. Os planos foram obtidos com `EXPLAIN (ANALYZE, BUFFERS)`, papel limitado `onentrega_app`, contexto transacional de empresa e RLS ativo. Nenhum dado real foi usado nessa massa. Os testes mantiveram as proteções de histórico do banco.

| Consulta de primeira página | Antes | Depois | Acessos a buffers antes → depois |
| --- | ---: | ---: | ---: |
| Filial com 20 pedidos aguardando entre 10 mil pedidos | 6,778 ms | 0,048 ms | 7.859 → 17 |
| Cliente com histórico concentrado, incluindo estatísticas multicoluna | 4,053 ms | 0,086 ms | 3.852 → 19 |
| Histórico de um produto entre movimentações da filial | 0,603 ms | 0,054 ms | 252 → 24 |

São execuções locais ilustrativas, não médias, percentis ou promessa de latência em produção. A comparação inclui cache aquecido para a fila e o histórico; o relatório de buffers soma hits e leituras. O ganho mais relevante é evitar leitura/filtragem e ordenação de milhares de linhas para retornar vinte registros. Os planos originais ficaram em `work/database-benchmark-*.log`; a geração da massa está em `work/database-benchmark.sql` e o segundo ensaio em `work/database-benchmark-warm.sql`.

Um GIN trigram em nome de cliente foi experimentado somente no banco sintético. Nos planos examinados, a busca `LIKE '%termo%'` com RLS continuou usando o índice da empresa e filtrando seus clientes, sem aproveitar o GIN. Ele não foi acrescentado ao produto. Isso evita custo de gravação e espaço sem ganho demonstrado nesse ambiente. A busca por trecho de nome continua sendo um ponto de atenção para empresas com cadastros muito grandes; consultas por telefone exato têm índice próprio. Não foram enfraquecidas políticas RLS nem alteradas propriedades de segurança de funções para forçar um plano. Referências: [pg_trgm](https://www.postgresql.org/docs/18/pgtrgm.html) e [ordem de avaliação sob RLS](https://www.postgresql.org/docs/18/ddl-rowsecurity.html).

## Constraints e Concorrência

Foram conferidas PKs, FKs, unicidade por empresa, NOT NULL, checks de valores/quantidades, versões e triggers de imutabilidade. A consulta aos catálogos encontrou **42 FKs com prefixo B-tree adequado**, nenhum índice inválido e nenhuma constraint não validada. O estado final possui 85 índices e mantém 21 tabelas com RLS forçado. Há também testes de regressão para a cobertura de índices das FKs e dos filtros de empresa.

Os reforços desta revisão são:

- **Um endereço principal ativo por cliente:** índice único parcial `(tenant_id, customer_id) WHERE is_active AND is_primary`, além de check que impede um endereço inativo de permanecer principal. A API continua exigindo exatamente um principal entre os endereços enviados; o índice garante no máximo um no banco.
- **Endereço pertencente ao cliente do pedido:** a FK agora associa empresa, cliente e endereço, impedindo também a referência a um endereço de outro cliente da mesma empresa.
- **Posição única de item:** `(tenant_id, order_id, position)` é único, mantendo a ordem do pedido sem posições duplicadas.
- **Histórico JSON consistente:** check exige objeto JSON com ID do pedido e versão correspondentes às colunas relacionais do evento. Os triggers existentes continuam impedindo edição/exclusão do histórico.

A alteração do endereço principal bloqueia somente a linha do cliente e libera/reocupa a posição de principal dentro da mesma transação. O estado intermediário não é confirmado; erros provocam rollback. Duas edições concorrentes com a mesma versão resultam em uma gravação e um conflito, mantendo um único endereço principal. A numeração dos pedidos continua serializada por empresa, sem bloqueio global entre contratantes.

Telefones de clientes continuam podendo se repetir, conforme a regra já definida. Unicidade de celular de login, placa por empresa, código de produto por empresa, número de pedido por empresa e identificadores de operação foi preservada. Índices e constraints não foram removidos apenas porque a base local ainda possui poucos registros. Referência: [constraints e suporte de índices para FKs](https://www.postgresql.org/docs/18/ddl-constraints.html).

## Coluna JSON

O catálogo do banco identificou apenas **`order_events.snapshot_json` (`jsonb`)**. Ela guarda a cópia imutável de uma versão do pedido, usada para auditoria e resposta idempotente de operações já confirmadas.

Os dados operacionais já são relacionais: cliente, telefone, endereço de entrega, canal, pagamento combinado, situação, totais e datas estão em `orders`; produtos, modalidades, quantidades e preços estão em `order_items`. O evento já possui `tenant_id`, `order_id`, `version`, `kind`, responsável e data em colunas próprias, com índices para sua consulta. Não foi identificado campo operacional que precise ser extraído exclusivamente desse JSON para viabilizar os filtros atuais.

O problema encontrado era a leitura desnecessária do documento completo para mostrar apenas a grade do histórico. A central agora solicita `summaryOnly=true`: o SQL projeta somente os metadados necessários, sem selecionar nem desserializar `snapshot_json`. No teste de integração, o resumo ficou menor que metade da resposta completa. A consulta completa permanece compatível e o conteúdo histórico não foi descartado ou refeito a partir do cadastro atual. Não há índice GIN no JSON porque as consultas atuais não filtram pelo conteúdo do documento. Sobre armazenamento e consulta: [tipos JSON do PostgreSQL](https://www.postgresql.org/docs/18/datatype-json.html).

## Validação e Aplicação

- **114 testes de backend aprovados**, incluindo seis novos testes desta revisão. Cobrem constraints por SQL, cobertura de índices, histórico resumido, edições concorrentes de cliente, 24 criações simultâneas de pedidos distribuídas entre duas empresas e rollback/reaplicação da migration.
- Build Vue e TypeScript estrito aprovados; **30 testes de navegador aprovados**.
- Antes da atualização local foi salva a cópia `work/checkpoints/2026-11-26-banco/before-migration.dump`.
- Essa cópia foi restaurada em outro banco e a migration foi aplicada com sucesso. Contagens e hashes agregados de clientes, endereços, pedidos, itens e eventos foram comparados: conteúdo preservado nas cinco tabelas.
- A migration foi aplicada na base local e a mesma comparação confirmou a preservação dos registros. Modelo EF e migrations estão alinhados, sem mudanças de modelo pendentes.
- O estado atualizado também foi salvo em `after-migration.dump`, restaurado em banco separado e auditado com sucesso. O código, os hashes dos arquivos e os resultados ficam no mesmo diretório de checkpoint. Os bancos temporários de ensaio e benchmark foram removidos.
- A migration possui caminho de retorno testado. Para reverter uma implantação, aplicar o rollback enquanto o código que contém essa migration ainda estiver disponível; trocar apenas o código pode deixar regras e fluxos incompatíveis.

O script `scripts/sql/review-database.sql` repete as verificações de metadados em uma transação somente de leitura, sem retornar registros pessoais. Os logs da validação estão em `work/database-*`; cópias e logs ficam fora do Git.

## Limites e Acompanhamento

A revisão melhora os caminhos implementados e mantém o isolamento entre empresas; ela não mede a capacidade máxima de uma instância. A quantidade de usuários simultâneos suportada depende de hardware, tamanho de cada empresa, mistura de leituras/gravações, conexões e picos reais. Os testes concorrentes verificam integridade, não são um ensaio de saturação.

Na preparação da produção, acompanhar consultas lentas e planos com o papel limitado, atualizar estatísticas e verificar autovacuum. Paginação por offset e contagens exatas permanecem pontos a medir para históricos muito grandes; paginação por cursor pode ser introduzida quando esse volume justificar a mudança. Novas tabelas devem manter o escopo de empresa e os índices das suas consultas e FKs.

A migration atual é transacional e adequada à base local. Criação de índices e validação de constraints podem bloquear gravações enquanto executam; em uma base de produção já volumosa, programar a implantação e avaliar uma estratégia com criação concorrente de índices. Os ajustes não alteram configuração global de memória, número de conexões ou permissões do banco.
