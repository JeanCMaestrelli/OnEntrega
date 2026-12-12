# OnEntrega — Especificação funcional da primeira versão

Data: 19/11/2026  
Estado: especificação do produto completo para revisão; a base de acesso e a central inicial já estão implementadas, conforme o guia de desenvolvimento.

## 1. Objetivo e público

Plataforma SaaS para distribuidores de gás e água coordenarem pedidos, entregadores e estoques na rua. A operação inicial de referência possui uma caminhonete e dois ou três motoboys, com possibilidade de expansão.

A caminhonete realiza entregas e funciona como base móvel para abastecer os motoboys. Os veículos podem sair com produtos destinados a pedidos e carga extra para novos pedidos na região.

Resultado esperado: aproveitar a carga e os trajetos dos veículos e reduzir retornos à base. O ganho deverá ser verificado no piloto, sem promessa prévia de percentual.

## 2. Decisões já acordadas

- Multitenancy desde o início, com dados isolados por empresa contratante.
- Estrutura para uma empresa possuir várias unidades de distribuição.
- Piloto com operação isolada por filial: cada unidade atende seus pedidos com seus entregadores, veículos e estoque. Compartilhamento de entregadores e movimentações entre filiais ficam para uma evolução, conforme a necessidade observada.
- Central web para o atendente e aplicativo móvel para os entregadores.
- Tecnologias confirmadas: API REST em ASP.NET Core/C# no backend, PostgreSQL como banco central, Vue na central web e Flutter/Dart no aplicativo dos entregadores.
- Mapas do piloto: MapLibre + OpenFreeMap na central e no Flutter, com Geoapify para rotas e geocodificação. Preparar a substituição por Google Maps sem acoplar pedidos, estoque ou jornadas ao fornecedor. Decisão de 26/11/2026, ainda não implementada; detalhes na [arquitetura](arquitetura-backend-v1.md#81-mapas-rotas-e-migração-de-provedor).
- Considerar plano pago de mapas/rotas somente após a solução funcionar bem no piloto, com estabilidade adequada e custo total inferior ao Google no mesmo volume de uso. Crescimento não exige migração automática; comparar qualidade, disponibilidade, suporte e custo antes de contratar.
- Funcionamento sem internet obrigatório no aplicativo: registrar entregas e recebimentos de pedidos já recebidos e sincronizar quando a conexão retornar.
- Jornada significa turno operacional: registrar horários de abertura, fechamento e eventos para rastreabilidade, sem controle de ponto ou apuração de horas trabalhadas.
- No piloto, cada entregador terá somente uma jornada ativa por vez em todo o sistema, vinculada a uma empresa e filial. Vínculos ativos em outras empresas são mantidos; para operar em outra empresa ou filial, é necessário encerrar e conferir a jornada anterior.
- Pedidos recebidos por telefone ou WhatsApp e cadastrados manualmente na primeira versão.
- Sugestão de entregador com base em localização, estoque disponível e compromissos existentes; confirmação pelo atendente.
- Controle de produtos cheios, recipientes vazios, reservas e transferências entre veículos.
- Identificação dos veículos pelo nome escolhido pelo distribuidor e pela placa, por exemplo: “Moto azul — AAA-0505”.
- Cadastro de clientes com histórico de pedidos, recebimentos e saldo em aberto.
- Permissão para pagamento posterior no cadastro do cliente, com autorização excepcional pela central.
- Pagamentos das entregas recebidos externamente e registrados manualmente.
- Empresas cadastradas e liberadas manualmente pelo administrador da plataforma.
- A plataforma cadastra o administrador inicial de cada empresa. Na própria central, esse administrador cria unidades, cadastra funcionários com celular e senha e define perfis/unidades autorizadas, sem intervenção do proprietário da plataforma. Contas existentes podem ser vinculadas explicitamente, preservando senha e demais vínculos.
- Estrutura de assinaturas e módulos preparada para integração futura com cobrança recorrente.
- Agente de WhatsApp integrado ao Evolution em etapa posterior, como módulo comercial adicional.

## 3. Limites da primeira versão

### Incluído

- Gestão das empresas, unidades, usuários e permissões.
- Produtos, preços, clientes, endereços, veículos e vínculos com entregadores.
- Jornada do entregador: abertura, carga, entregas, transferências e fechamento.
- Pedidos, reservas, atribuição, aceite, conclusão, cancelamento e ocorrências.
- Mapa operacional com horário da última localização recebida.
- Sugestão de entregador elegível e escolha manual justificada quando necessário.
- Estoque por local de custódia: base/unidade e veículo.
- Registro de recebimentos, pagamentos parciais e contas a receber.
- Consulta local dos pedidos já recebidos e registro persistente de entregas sem conexão, com sincronização posterior e tratamento de conflitos.
- Histórico auditável das ações relevantes.
- Cadastro de plano, assinatura, módulos e situação de acesso por empresa.

### Posterior

- Atendimento automático por WhatsApp e criação de pedidos pelo agente.
- Integração com plataforma de cobrança recorrente das assinaturas.
- Contratação autônoma pelo site e cobrança automática de módulos adicionais.
- Distribuição de pedidos sem confirmação humana e otimização avançada de rotas.

### Fora deste escopo

- Processamento de pagamentos das entregas e integração com maquininhas.
- Contabilidade, emissão fiscal, folha de pagamento e comissões.
- Controle de ponto, cálculo de horas trabalhadas, horas extras e banco de horas.
- Aplicativo de compras ou conta com login para o consumidor final.

## 4. Estrutura e isolamento

Hierarquia: plataforma → empresa contratante (tenant) → unidades.

A empresa é dona de seus clientes, catálogo, usuários, veículos, pedidos e registros financeiros. A unidade identifica a base operacional, os estoques e a origem dos pedidos. A mesma pessoa pode ser cliente de empresas diferentes, com cadastros e saldos independentes.

O contexto da empresa deve ser validado pelo servidor em cada operação. Identificadores enviados pelo aplicativo não concedem acesso por si só. O isolamento inclui consultas, alterações, arquivos, relatórios, tarefas em segundo plano, notificações e localização em tempo real.

Padrão proposto: clientes e catálogo compartilhados entre unidades da mesma empresa; estoques e operação separados por unidade. Preço por unidade e acesso de usuários a múltiplas unidades ainda precisam de detalhamento.

Decisão confirmada para o piloto: a central de cada filial mostra e aciona somente os entregadores em operação naquela unidade. Pedido, turno do entregador, veículo e estoque envolvidos devem pertencer à mesma filial. Produtos cheios e recipientes vazios retornam à base da própria filial; repasses na rua continuam permitidos entre a caminhonete e as motos da mesma unidade. Ter permissão administrativa em várias unidades não autoriza despachar entre elas. O compartilhamento entre filiais depende de uma etapa futura que trate também a custódia e a devolução dos recipientes vazios.

## 5. Perfis e permissões

| Perfil | Responsabilidades |
| --- | --- |
| Administrador da plataforma | Cadastrar empresas, planos, módulos e assinaturas; liberar ou suspender acesso |
| Administrador da empresa | Gerenciar unidades, equipe, preços, permissões e operação; autorizar ajustes |
| Atendente | Cadastrar clientes e pedidos, distribuir entregas e acompanhar a operação |
| Entregador | Acessar tarefas atribuídas, carga própria, transferências e registros de suas entregas |

Permissões específicas: permitir pagamento posterior, autorizar exceção de crédito, registrar quitação, cancelar pedido, ajustar estoque, estornar recebimento e conferir fechamento.

Padrão proposto: atendentes não recebem todas essas permissões automaticamente; o administrador as concede. O administrador da plataforma não tem acesso irrestrito aos dados operacionais dos clientes. Eventual acesso de suporte deverá ser específico e auditado.

## 6. Cadastros e informações essenciais

| Cadastro | Informações principais |
| --- | --- |
| Empresa e unidade | Nome, identificação, contato, endereço da base e situação |
| Usuário | Nome, acesso, empresa, unidades autorizadas, perfil e situação |
| Cliente | Nome, telefone, endereços, referências, observações e permissão para pagamento posterior |
| Produto | Código, nome e preços independentes por modalidade: Carga, Recipiente + Carga e Somente Recipiente |
| Veículo | Nome do veículo (ex.: Moto azul), placa (ex.: AAA-0505), tipo, unidade e situação operacional |
| Jornada (turno operacional) | Entregador, veículo, unidade, horários de abertura e fechamento, carga inicial e conferência final |
| Pedido | Cliente, endereço confirmado, itens, preços registrados, total, pagamento combinado e observações |

Produtos iniciais de referência: gás de 13 kg e água de 20 litros. O catálogo deve permitir outros produtos. A capacidade de carga e a composição permitida por veículo serão configuráveis e precisam ser validadas para a operação real; os exemplos da conversa não constituem parâmetros técnicos de transporte.

### Produto único, condição física e modalidade de venda

Decisão confirmada: cadastrar cada produto uma única vez. Cheio e vazio são condições do recipiente no estoque, coexistindo em quantidades diferentes por produto e local. Não cadastrar gás cheio/gás vazio ou água cheia/água vazia como produtos diferentes.

- **Carga:** entrega um cheio e recolhe um vazio por unidade; cobra a carga.
- **Recipiente + carga:** entrega um cheio sem recolher vazio; cobra o valor total configurado dessa modalidade.
- **Somente recipiente:** entrega um vazio sem recolher outro; cobra o recipiente vazio.

Cada produto permite habilitar as modalidades oferecidas e informar preços independentes, sem presumir que o preço completo seja a soma dos demais. Cada item do pedido deve registrar produto, modalidade, quantidade, preço acordado e expectativa de retorno. O aplicativo do entregador mostrará essas informações explicitamente, com instrução de entregar cheios/vazios e recolher ou não vazios. Mudanças posteriores no catálogo não alteram pedidos já registrados. A sugestão de entregador e a reserva consideram o saldo na condição exigida: venda de recipiente vazio exige vazios disponíveis.

Na conferência da jornada, entregas por troca aumentam os vazios esperados e vendas de recipientes explicam a saída definitiva. Exemplo: carga de dez águas cheias com dez trocas espera dez vazios; sete trocas e três cheios não entregues espera sete vazios e três cheios; sete trocas e três vendas de recipiente + carga espera sete vazios, com três recipientes vendidos nos pedidos. Cargas adicionais, transferências e outras devoluções registradas também entram no cálculo. Diferenças devem ser apresentadas e resolvidas, sem serem tratadas automaticamente como vendas. A implementação operacional pertence aos módulos de estoque/pedidos/jornada; nesta etapa o catálogo e seus preços estão implementados.

### Devolução posterior do recipiente

Requisito acrescentado: permitir que uma entrega por troca seja concluída com devolução posterior do recipiente. Exemplo: o cliente recebe um botijão cheio antes de esvaziar o anterior. Continua sendo uma troca, com cobrança da carga; não é uma venda de recipiente + carga nem uma autorização de pagamento posterior.

- Prever a opção **Devolver Recipiente Depois** por item do pedido, com quantidade autorizada, motivo e responsável. O entregador deve ver a quantidade a entregar, a recolher agora e a deixar pendente; não transformar automaticamente todo vazio não recolhido em devolução autorizada.
- Registrar a pendência somente conforme a entrega física confirmada: quantidade sujeita à troca menos quantidade efetivamente recolhida. Identificar empresa, filial de origem, cliente, produto e item da entrega. Não compensar gás com água, produtos diferentes ou pendências de outras empresas/filiais.
- Mostrar no cliente os recipientes pendentes e o histórico de devoluções. Permitir devolução total ou parcial em entrega futura ou em recolhimento separado pela mesma filial, vinculada às pendências que está quitando. Não criar valor financeiro ou cobrar automaticamente pelo casco; eventual venda exige uma operação explícita.
- Baixar a pendência e registrar o recebimento físico uma única vez, na custódia de quem recebeu. Um vazio recolhido na rua entra no veículo e só entra na base quando efetivamente descarregado; não aumentar os dois estoques simultaneamente.
- Na conferência, separar recipientes devolvidos, vendidos e pendentes com clientes. Exemplo: dez águas entregues por troca, com oito vazios recolhidos e duas devoluções posteriores autorizadas, correspondem a oito vazios no veículo e dois recipientes pendentes com clientes. Essas pendências documentadas não são falta do entregador e não impedem, por si só, o encerramento de sua jornada após a conferência e sincronização; continuam abertas para a filial.
- Preservar autorização, quantidades e responsável nos registros offline. Reenvios não podem duplicar pendências ou devoluções; divergências devem permanecer visíveis para reconciliação, sem apagar a entrega física.

Autorização implementada: **Autorizar devolução posterior de recipiente** no cadastro do cliente, independente da permissão financeira, com concessão pelo administrador com acesso a todas as unidades. Cada futuro pedido deve indicar explicitamente se usará essa autorização. Prazo combinado, limites e permissões para exceções ainda serão definidos; não presumir um prazo ou limite automático.

A central possui autorização no cadastro do cliente, extrato por filial/produto, pendências manuais e devoluções parciais recebidas fisicamente na base, integradas ao estoque. Veja [Extrato de Recipientes](recipientes.md). Pedidos, entregas, recolhimento em veículos e conferência da jornada ainda serão integrados; o lançamento manual não representa uma nova entrega nem movimenta produtos cheios.

### Identificação dos veículos

Decisão confirmada: cadastrar o nome do veículo e a placa, em campos separados, e apresentá-los juntos para identificação rápida, por exemplo: “Moto azul — AAA-0505”. O nome é escolhido pelo distribuidor e não precisa seguir numeração sequencial.

- Mostrar nome e placa na central, no detalhe do veículo, na abertura do turno e nas transferências. Exibir também o entregador vinculado ao turno quando houver, mantendo-o separado da identificação permanente do veículo.
- Permitir busca por placa, independentemente de letras maiúsculas/minúsculas e separadores de apresentação.
- Padrão proposto: placa obrigatória e sem duplicidade entre veículos da mesma empresa, inclusive de unidades diferentes. Não usar unicidade global entre empresas nem revelar cadastros de outros tenants.
- Manter um identificador interno estável para vincular estoque, turnos e histórico. Correções de placa devem ser auditadas e não criar um novo veículo nem perder seus vínculos.

## 7. Fluxos operacionais

### 7.0 Turno operacional e registro de horários

Decisão confirmada: a jornada é uma sessão de operação, não um registro de ponto. Nas telas, usar “turno operacional”, com ações de abertura e fechamento.

O entregador pode ter acesso ativo a várias empresas, mas abre somente uma jornada por vez no sistema inteiro, mesmo usando aparelhos diferentes. Durante essa jornada, recebe apenas pedidos da empresa e filial do turno. Trocar a empresa selecionada ou sair do aplicativo não encerra a jornada nem libera disponibilidade. Uma jornada em fechamento, com carga, entregas, sincronização ou conferência pendentes, continua impedindo outra abertura. A liberação ocorre somente após o encerramento definitivo, com entregas resolvidas e carga conferida.

- Registrar quem abriu e encerrou o turno, quando e com qual veículo e unidade.
- Associar ao turno as cargas, entregas, transferências, recebimentos, devoluções e conferências, com horários e responsáveis.
- Usar esses horários para reconstruir a operação e identificar a responsabilidade sobre produtos e valores.
- Não calcular horas trabalhadas, intervalos trabalhistas, horas extras, banco de horas ou remuneração a partir desses registros.
- Em eventos offline, preservar separadamente o horário informado pelo aparelho e o horário de recebimento no servidor, sinalizando eventuais divergências.
- A troca de entregador em um veículo precisa preservar a separação de responsabilidades e registrar a passagem da carga; o procedimento detalhado será definido antes da implementação.

### 7.1 Abertura e carregamento

1. Com conexão, o entregador inicia sua jornada vinculado a uma empresa, filial e veículo. O servidor verifica atomicamente que não existe outra jornada ativa para sua identidade em nenhuma empresa.
2. O responsável registra os produtos e recipientes que saem da base.
3. O entregador confirma o recebimento da carga.
4. O sistema registra a movimentação da base para o veículo, sem duplicar o estoque.
5. A central passa a acompanhar disponibilidade, tarefas e última localização.

### 7.2 Cadastro e distribuição de pedido

1. O atendente encontra ou cadastra o cliente.
2. Confirma o endereço específico da entrega, os itens, valores, troca de recipientes e pagamento combinado.
3. O sistema verifica os veículos com estoque disponível para todos os itens.
4. Exibe candidatos, estoque, compromissos, atualização da localização e motivo da sugestão.
5. O atendente confirma o entregador ou escolhe outro candidato elegível.
6. A atribuição reserva os itens de forma indivisível e inclui o pedido na fila do entregador.
7. O entregador aceita ou recusa. A central acompanha a resposta.

Padrão proposto: um pedido é atendido integralmente por um veículo. Divisão do mesmo pedido entre veículos fica fora da primeira versão. Sem candidato elegível, o pedido continua aguardando.

### 7.3 Entrega e recebimento

1. O entregador consulta a tarefa e abre a navegação.
2. No local, registra os produtos entregues e os recipientes vazios recebidos.
3. Registra o valor efetivamente recebido e a forma de pagamento.
4. Se houver saldo pendente, o sistema verifica a permissão do cliente ou a autorização excepcional disponível. Sem conexão, usa os dados previamente sincronizados; exceções não autorizadas são registradas como ocorrência para a central, sem apagar o que ocorreu fisicamente.
5. Confirma a conclusão; conectado, o sistema baixa os produtos, encerra a reserva, registra os vazios e atualiza o saldo do pedido. Sem conexão, persiste o registro e atualiza a visão local da carga, indicando sincronização pendente; a visão central só é atualizada após processamento no servidor.

A conclusão da entrega e a situação do pagamento são independentes. A confirmação deve ser recuperável em caso de falha de comunicação, sem duplicar baixa de estoque ou recebimento.

### 7.4 Reabastecimento na rua

1. Central ou entregador propõe uma transferência, com origem, destino, itens e ponto de encontro.
2. A origem só pode comprometer produtos disponíveis, preservando reservas de clientes.
3. A origem confirma o que repassou; o destino confirma o que recebeu.
4. O sistema conclui a movimentação uma única vez e mantém seu histórico.
5. Recipientes vazios que retornem à caminhonete também são registrados.

Padrão proposto: itens comprometidos com uma transferência ficam indisponíveis para novos pedidos. Após a confirmação de saída e antes do aceite de recebimento, ficam em trânsito. Divergências ficam visíveis para resolução pela central, sem liberação automática dos produtos.

### 7.5 Retorno e fechamento

1. São conferidos produtos cheios e recipientes vazios devolvidos à base.
2. São apresentados os recebimentos registrados, separados por forma de pagamento.
3. O responsável confere o dinheiro entregue e os registros externos disponíveis dos demais meios.
4. Diferenças de estoque ou valores são registradas com justificativa.
5. A jornada é encerrada definitivamente somente após resolver suas entregas, conferir a carga e tratar as pendências de sincronização/conferência. Pedidos ainda na fila da central preservam o histórico, sem manter atribuições ou carga não resolvidas com o entregador.

Fechamento não representa conciliação automática de cartões. O procedimento detalhado para jornadas com tarefas pendentes será validado com a operação; enquanto o fechamento não for definitivo, a jornada continua bloqueando uma nova abertura em qualquer empresa.

## 8. Regras da sugestão de entregador

A sugestão deve primeiro verificar elegibilidade: mesma empresa e mesma filial do pedido, unidade autorizada, turno aberto e acesso e veículo ativos. Proximidade ou estoque em outra filial não tornam o entregador elegível. Conforme o fluxo de entregas parciais adotado posteriormente, carga insuficiente permite atribuição com pendência; a sugestão prioriza carga completa e depois atendimento parcial, sempre descontando reservas anteriores.

Decisão de 08/12/2026: dentro de cada grupo de carga, priorizar a menor distância conhecida. A primeira implementação compara distância aproximada em linha reta, sem chamadas adicionais ao provedor. Viagens em aberto aparecem na seleção e servem para desempate. Tempo estimado por ruas e abastecimentos combinados permanecem como evolução futura.

O atendente visualiza a razão da sugestão e pode escolher outro candidato elegível. GPS com mais de dois minutos não participa da comparação de distância. Sem destino marcado, permissão de GPS ou localização recente, a interface informa a limitação e permite decisão pela carga, sem afirmar proximidade. O fluxo implementado está detalhado em `mapa-operacao.md`.

## 9. Pedidos, estoque e concorrência

Estados operacionais propostos do pedido: aguardando → aguardando aceite → aceito → em entrega → entregue. Cancelamento encerra o pedido; tentativa sem sucesso gera ocorrência e decisão da central.

- Atribuir reserva; entregar consome. Cancelamento anterior ao aceite libera a reserva. Depois do aceite ou diante de dúvida sobre o recebimento da tarefa pelo aplicativo, exige confirmar que a entrega não ocorreu; sem comunicação, mantém a reserva até a reconciliação.
- Recusa libera a reserva do veículo e devolve o pedido à fila da central.
- Reatribuir deve transferir a reserva com segurança, sem reservar nos dois veículos.
- Um veículo pode ter vários pedidos e carga adicional livre.
- Estoque disponível considera reservas de pedidos e de transferências.
- Operações simultâneas não podem comprometer a mesma última unidade.
- Alterar itens após a atribuição exige revalidar estoque e reservas.
- Depois do aceite, alterações, cancelamentos e reatribuições dependem de confirmação de interrupção pelo entregador ou reconciliação explícita pela central. Uma solicitação enviada não equivale a uma alteração recebida pelo aplicativo sem conexão.
- Atraso no aceite gera aviso à central; prazo e eventual ação automática serão definidos depois.
- Produto fisicamente entregue não retorna ao estoque apenas porque o pedido foi cancelado no sistema. Devoluções exigem movimentação própria.
- Histórico de movimentações e ajustes deve identificar responsável, horário, origem, destino e motivo.

## 10. Conta do cliente e recebimentos

O cliente possui um cadastro interno, sem necessidade de login. O histórico apresenta pedidos, valores originais, recebimentos, reversões e saldo em aberto.

Situação financeira proposta: pendente, parcialmente pago ou pago, calculada a partir dos valores registrados. Cancelamentos e devoluções devem ajustar a obrigação sem apagar o histórico.

- A permissão de pagamento posterior pertence ao cliente dentro daquela empresa.
- Habilitar a permissão não transforma automaticamente seus pedidos em vendas a prazo.
- Sem permissão, saldo pendente exige autorização excepcional de usuário habilitado.
- Sem conexão, a permissão e as autorizações previamente sincronizadas orientam o entregador. Se a entrega física já ocorreu sem autorização suficiente, registra-se o fato e a pendência de revisão; o sistema não aprova crédito automaticamente nem impede a preservação do registro.
- Cada recebimento registra valor, forma, data, responsável e pedidos quitados.
- Um recebimento pode quitar um ou mais pedidos, com alocação explícita e sem contagem duplicada.
- Valor excedente não deve ser convertido silenciosamente em crédito. Crédito antecipado fica fora da primeira versão.
- Correções financeiras devem gerar reversão e novo registro, preservando o original.
- Saldo aberto e vencimento são conceitos diferentes. Não classificar como atrasado sem data de vencimento.

Limites de crédito, juros, lembretes de cobrança e política de vencimento não foram definidos. Não devem ser presumidos como funcionalidades acordadas.

## 11. Telas previstas

### Administração da plataforma

- Empresas: cadastro, situação e liberação de acesso.
- Planos e módulos: recursos contratáveis e configuração inicial.
- Assinatura da empresa: plano, valor, periodicidade, módulos e situação.

### Central web

- Operação: mapa, pedidos aguardando, tarefas em andamento e veículos com estoque disponível.
- Novo pedido: cliente, endereço, itens, pagamento e sugestão de entregador.
- Detalhe do pedido: histórico, atribuição, ocorrências e situação financeira.
- Clientes: cadastro, endereços, permissão de pagamento posterior e extrato.
- Estoque: base, veículos, carga, devoluções, transferências e ajustes autorizados.
- Recebimentos: registro de quitações e consulta de saldos.
- Turnos operacionais: abertura, acompanhamento e conferência do fechamento, com horários e responsáveis.
- Configurações: unidades, equipe, veículos, catálogo, preços e permissões.

### Aplicativo do entregador

- Abertura do turno operacional e confirmação da carga.
- Pedidos recebidos, aceite/recusa e fila de entregas.
- Detalhe da entrega e navegação.
- Conclusão: produtos, vazios e recebimentos.
- Minha carga: disponível, reservada e recipientes vazios.
- Transferências: propostas, confirmações e divergências.
- Ocorrências e fechamento do turno operacional.
- Indicador de conexão, quantidade de registros aguardando sincronização e pendências que exigem atenção.

## 12. Assinaturas e módulos

A assinatura da plataforma é independente dos pagamentos das entregas.

A primeira versão permite cadastro e gestão manual de plano, valor, periodicidade, período de teste, módulos e situação de acesso. A nomenclatura proposta inclui em teste, ativa, em atraso, suspensa e cancelada; inadimplência não deve causar suspensão sem política previamente definida.

Preparação para integração futura:

- Regras de acesso e módulos verificadas no servidor.
- Identificadores externos opcionais para cliente, assinatura e cobrança.
- Separação entre assinatura comercial, cobranças e acesso efetivo.
- Histórico de mudanças e origem manual ou externa de cada atualização.
- Ponto de integração independente do fornecedor de pagamentos.
- Futuro processamento de eventos com autenticação, deduplicação e tratamento de eventos fora de ordem.

Na primeira versão, não haverá cobrança automática, contratação pelo site ou promessa de integração ativa. Avisos, tolerância, suspensão e reativação precisam de política comercial antes da automação.

O futuro agente de WhatsApp será um módulo habilitado por empresa e usará as mesmas regras de criação de pedidos, estoque e permissões da central.

## 13. Funcionamento sem internet e sincronização

Decisão confirmada: a falta de internet não pode impedir o registro das entregas. O aplicativo deve permitir a continuidade dos pedidos já recebidos, guardando os registros no aparelho e sincronizando depois.

### 13.1 Operação local obrigatória

- Disponibilizar os pedidos já sincronizados, com itens, preços, endereço, contato, referências e instruções, mesmo após fechar e reabrir o aplicativo sem conexão.
- Manter a carga conhecida, as reservas e as permissões necessárias aos pedidos em andamento no aparelho.
- Permitir registrar conclusão, produtos entregues, recipientes recebidos, valor, forma de pagamento, saldo pendente e ocorrências sem internet.
- Persistir a ação antes de exibir sucesso local, com identificação única e horários do registro e do posterior recebimento no servidor.
- Atualizar a visão local da carga para evitar reutilizar um produto já entregue, sem apresentar essa visão como saldo confirmado pela central.
- Mostrar separadamente “entrega registrada — sincronização pendente”, “sincronizada” e “requer revisão”. Situação de sincronização não substitui os estados operacional e financeiro.
- Não depender de mapas online para consultar endereço e registrar a entrega. Navegação e mapas sem conexão não estão garantidos por este requisito.

O primeiro acesso e a preparação da jornada precisam de conexão para autenticação e carregamento dos dados. Pedidos que nunca chegaram ao aparelho não podem ser consultados sem internet. O início de uma jornada inteiramente sem conexão não integra o requisito confirmado.

### 13.2 Retorno da conexão

- Sincronizar automaticamente quando houver conexão e o aplicativo puder executar; permitir tentativa manual e informar quando uma ação do usuário for necessária.
- Manter uma fila persistente até a confirmação do servidor, inclusive após falha de rede, reinício do aplicativo ou resposta perdida.
- Repetir envios sem duplicar entrega, baixa de estoque, entrada de vazios ou recebimento.
- Processar ações relacionadas em ordem causal, sem usar somente o relógio do celular para resolver conflitos.
- Validar empresa, usuário, jornada, atribuição, valores e versões dos dados antes de consolidar os efeitos.
- Consolidar a conclusão e seus efeitos de forma indivisível no servidor; conflitos ficam pendentes para revisão, sem aplicação parcial silenciosa.
- Preservar registros com conflito e seus dados originais. A central resolve a divergência com histórico auditável, sem sobrescrever fatos automaticamente nem forçar novo lançamento de um pagamento já registrado.

### 13.3 Visibilidade e reservas na central

- Exibir a última comunicação e a última localização, sem simular rastreamento ao vivo quando o aparelho estiver sem conexão.
- Manter os produtos reservados até receber a conclusão ou reconciliar uma interrupção. A ausência de comunicação não libera estoque.
- Não redistribuir automaticamente uma tarefa já recebida pelo entregador sem confirmar sua interrupção.
- Padrão proposto: não incluir entregadores sem comunicação recente na sugestão automática de novos pedidos. Envio manual permanece aguardando confirmação, sem promessa de recebimento.
- Reservas existentes não podem ser ignoradas por uma transferência ou por uma edição feita durante a desconexão.

### 13.4 Transferências e autorizações

O requisito confirmado cobre entregas de pedidos já recebidos. A forma de realizar transferências entre dois aparelhos sem conexão ainda será detalhada; não se presume que ambos possam criar estoque disponível independentemente.

Proposta para transferências previamente sincronizadas: permitir registrar as confirmações locais e consolidar a movimentação quando o servidor receber e validar as duas partes. Produtos recebidos ficam identificados como pendentes de conferência/sincronização, sem liberação central antecipada. Transferências espontâneas totalmente sem conexão precisam de fluxo próprio antes de serem implementadas.

Permissão de pagamento posterior usa a versão previamente sincronizada e mantém sua referência no registro. Mudança de permissão durante a desconexão exige revisão quando houver divergência; não apaga a entrega nem o valor efetivamente recebido.

### 13.5 Proteção e recuperação

- Isolar e proteger os dados locais por empresa, usuário e jornada; trocar de conta não pode expor a carga ou os clientes de outro usuário.
- Renovar autenticação quando necessário para sincronizar, preservando a fila pendente e sem descartá-la ao encerrar a sessão.
- Não prometer revogação instantânea em aparelho sem conexão. Definir duração da autorização local e tratamento de bloqueios antes da implementação.
- Preservar registros ainda não enviados quando houver bloqueio, sem dar acesso a novas operações não autorizadas. Importação de eventos após revogação exige reconciliação auditável.
- Não concluir o fechamento definitivo da jornada enquanto existirem registros locais conhecidos ainda não sincronizados ou conflitos sem resolução.
- Validar persistência, recuperação e localização em segundo plano em dispositivos reais antes do piloto.
- Manter trilha de auditoria, proteção de acesso e estratégia de backup/restauração do servidor. A fila local protege contra falhas de conexão e reinício, mas não garante recuperação em caso de perda ou destruição do aparelho antes do envio.

## 14. Cenários mínimos de aceite

1. Usuário da empresa A não consegue consultar, alterar ou receber eventos da empresa B, mesmo conhecendo identificadores válidos.
2. Dois atendentes tentam reservar o último botijão: somente uma atribuição é confirmada.
3. Pedido com gás e água não sugere veículo que possua apenas um dos produtos.
4. Veículo possui dez botijões e oito reservados: somente dois estão livres para novos pedidos ou transferências.
5. Recusa confirmada ou cancelamento anterior ao aceite libera a reserva, sem alterar a carga física. Após aceite, interrupção exige confirmação ou reconciliação.
6. Transferência confirmada atualiza origem e destino uma única vez; repetição de requisição não duplica movimentação.
7. Divergência de transferência aparece para a central e não vira estoque disponível automaticamente.
8. Pedido de R$ 150 com recebimento de R$ 100 fica entregue, parcialmente pago e com R$ 50 em aberto, quando autorizado.
9. Quitação posterior de R$ 50 zera esse saldo e preserva os dois recebimentos.
10. Cliente sem permissão não pode ficar com saldo pendente sem autorização excepcional registrada.
11. Localização desatualizada aparece como tal e não sustenta uma promessa falsa de tempo de chegada.
12. Reenvio de uma confirmação de entrega não duplica recebimento, baixa de produtos ou entrada de vazios.
13. Módulo não contratado não pode ser utilizado por chamada direta ao servidor.
14. O fechamento mostra diferenças para conferência, sem ajustar estoque ou dinheiro silenciosamente.
15. Sem internet, o entregador consulta um pedido já recebido e registra entrega, vazios e recebimento; fechar e reabrir o aplicativo preserva os dados e a fila pendente.
16. Ao reconectar, os registros são sincronizados; perda da resposta e reenvios não duplicam efeitos, e a central recebe os dados financeiros e de estoque consistentes.
17. Cancelamento solicitado pela central durante a desconexão não libera automaticamente a reserva de um pedido já aceito nem permite atribuí-lo a outro entregador como se a interrupção estivesse confirmada.
18. Entrega registrada offline em conflito com alteração na central permanece recuperável e visível para revisão, sem apagar recebimentos ou aplicar efeitos parciais silenciosos.
19. Falta de permissão de pagamento posterior não impede preservar uma entrega física já ocorrida: a exceção fica destacada para revisão sem aprovação automática de crédito.
20. Autenticação expirada ou troca de conta não apaga a fila nem expõe dados de outra empresa; a sincronização exige o contexto autorizado e trata bloqueios por reconciliação.
21. A central mostra comunicação e posição desatualizadas e mantém as reservas durante a desconexão; fechamento definitivo aguarda sincronização e resolução das pendências.
22. Abertura, fechamento e movimentações do turno registram horários e responsáveis, sem gerar controle de ponto ou cálculo de horas trabalhadas; eventos offline preservam também o horário de sincronização.
23. A central permite buscar um veículo pela placa e apresenta sua identificação junto ao nome/apelido. A validação proposta evita duplicidade dentro da empresa após normalização, sem consultar ou expor veículos de outras empresas.
24. Duas filiais da mesma empresa mantêm suas operações separadas: um pedido não pode ser sugerido ou atribuído a um entregador em turno de outra filial, mesmo manualmente. Repasses entre veículos, cargas e devoluções de cheios/vazios também exigem a mesma filial, inclusive após sincronizar registros offline.
25. Um entregador com vínculos ativos em duas empresas só consegue manter uma jornada ativa no sistema. Aberturas simultâneas em empresas/aparelhos diferentes confirmam apenas uma jornada. O fechamento pendente e a troca de tela/conta não liberam outra abertura; após o encerramento definitivo e a conferência das entregas/carga, ele pode iniciar a jornada na outra operação.

## 15. Decisões em aberto antes da implementação

Estas perguntas detalham a execução; não reabrem o objetivo do produto.

- Aplicativo móvel: plataformas do piloto, duração da autorização local, recuperação de acesso e transferências com dois aparelhos sem conexão. O registro offline de entregas já está confirmado como obrigatório.
- Unidades: preços compartilhados ou distintos e detalhamento das permissões de acesso. Entregas e transferências entre filiais estão fora do piloto; eventual evolução deve resolver a custódia e o retorno dos recipientes vazios.
- Estoque: entrada de mercadoria, carga inicial e tratamento de perdas/danos. Condição cheio/vazio e as três modalidades de venda já estão definidas acima.
- Pedidos: área atendida, taxa de entrega, descontos, edição após aceite e política de devolução.
- Recebimentos: vencimento, troco, formas aceitas e quem pode autorizar cada exceção.
- Sugestão: frequência de atualização de localização, critérios para recalcular trajetos e prioridade entre tarefas. Provedores do piloto e preparação para Google definidos na arquitetura; quotas e configuração serão validadas na implementação.
- Veículos: capacidade real e regras de composição de carga validadas para o piloto.
- Assinaturas: planos comerciais, tolerância, avisos e acesso durante suspensão.
- Operação: prazo de aceite, critérios de comunicação desatualizada e procedimentos de reconciliação e encerramento com tarefas pendentes.

## 16. Sequência sugerida de construção

1. Fechar decisões operacionais essenciais e desenhar as telas principais.
2. Definir arquitetura, modelo de dados e isolamento por empresa.
3. Implementar acesso, empresas, unidades e cadastros.
4. Implementar estoque, jornadas, pedidos e reservas.
5. Implementar aplicativo com persistência local, sincronização, localização, distribuição e entregas; validar recuperação e conflitos desde o início.
6. Implementar transferências, recebimentos e fechamento.
7. Validar cenários de aceite e realizar piloto com um distribuidor.
8. Ajustar a operação; integrar cobrança recorrente e, em etapa própria, o agente de WhatsApp.

As tecnologias principais foram confirmadas na seção 17. Versões, bibliotecas complementares, fornecedores, prazos e orçamento ainda serão definidos.

## 17. Direção técnica

### Escolhas confirmadas

| Componente | Tecnologia | Responsabilidade |
| --- | --- | --- |
| Backend | ASP.NET Core com API REST em C# | Regras de negócio, autenticação, autorização, isolamento por empresa e persistência central |
| Banco central | PostgreSQL | Persistência dos dados das empresas e da plataforma, com integridade e transações para a operação |
| Central web | Vue | Interface do atendente, administração da empresa e administração da plataforma |
| Aplicativo dos entregadores | Flutter, com Dart | Interface móvel, registros locais e sincronização com a API |

Vue e Flutter são as duas interfaces do produto: Vue atende o navegador no computador; Flutter atende os celulares dos entregadores. Ambos usam o mesmo backend. O uso de C# no servidor não exige que o aplicativo móvel utilize MAUI.

Android e iPhone são os alvos planejados do aplicativo; versões mínimas e aparelhos do piloto ainda precisam ser definidos. A escolha de Flutter não dispensa adaptação e validação por plataforma.

### Propostas complementares para detalhar na arquitetura

- Vue 3 com TypeScript para a central web.
- Entity Framework Core com o provedor Npgsql para acesso ao PostgreSQL.
- Banco compartilhado com identificação da empresa nos registros operacionais, restrições e relacionamentos que impeçam vínculos entre empresas. Avaliar políticas de Row-Level Security como proteção adicional, com contexto de tenant validado e credenciais de aplicação sem privilégios de desvio dessas políticas.
- Backend único organizado em módulos, com limites claros entre pedidos, estoque, clientes, recebimentos e assinaturas.
- SignalR para atualização da central, com autorização por empresa/unidade. Reconexão exige recuperar o estado atual pela API; eventos em tempo real não substituem a persistência.
- SQLite no aplicativo para dados operacionais e fila persistente de sincronização.
- O aplicativo sincroniza pela API; não acessa o PostgreSQL diretamente nem replica suas tabelas de forma irrestrita. O servidor valida e consolida os eventos recebidos.
- Avaliar PostGIS para consultas geográficas conforme o desenho da sugestão de entregador. Não substitui o serviço de cálculo de rotas pelas ruas.
- Identificadores únicos de operações, controle de versões e transações para evitar duplicidades e tratar conflitos de sincronização.
- Validar em Android e iPhone reais, antes do aplicativo completo, o registro offline, a recuperação após reinício, a sincronização e a localização durante o turno com tela bloqueada ou outro aplicativo aberto.

Mapas e rotas do piloto estão definidos, com preparação para migração a Google Maps; a integração e as versões dos SDKs ainda serão implementadas e validadas. Hospedagem, notificações e demais bibliotecas e versões continuam a detalhar. O contrato da API deverá servir à central e ao aplicativo e permitir o futuro módulo de atendimento sem duplicar regras de negócio.

## 18. Desdobramento técnico

- [Modelo de dados inicial](modelo-dados-v1.md): entidades, vínculos, reservas, contas a receber e sincronização.
- [Arquitetura inicial do backend](arquitetura-backend-v1.md): módulos, organização da solução, transações, API e validações.

Esses documentos descrevem o produto e o desenho técnico completo. A primeira etapa do backend e a central inicial Vue já foram implementadas; consulte o [guia de desenvolvimento](desenvolvimento.md) e o [guia da central](central-web.md) para execução, testes e limites do que está disponível. Regras funcionais ainda em aberto continuam identificadas para validação.
