# Estado do Projeto e Decisões — 09/12/2026

Registro para retomar o desenvolvimento após as revisões operacionais, do banco e o primeiro teste de carga. O usuário confirmou a continuidade com a arquitetura atual. Os relatórios abaixo preservam o escopo e os limites de cada validação; não representam uma certificação completa de produção.

## Funcionalidades Disponíveis

- Central Vue e API .NET com identidades globais, vínculos e permissões por empresa/filial, credencial PostgreSQL limitada, FKs compostas e RLS forçado.
- Clientes e endereços com localização consultada/ajustada pelo operador e salva para reutilização. Geoapify permanece no backend; MapLibre e OpenFreeMap compõem o mapa do piloto.
- Estoque da base, carga física por turno, reservas, reposição pela base e entre veículos da mesma filial e conferência de encerramento.
- Pedidos com atribuição por viagem, divisão entre entregadores, entregas parciais, pagamentos e recipientes pendentes e recebimentos posteriores na central.
- Mapa operacional com entregadores e destinos, ícones por veículo, identificação dos marcadores, carga expansível, criação de pedido e atribuição em etapas na coluna lateral.
- Sugestão de entregador prioriza carga completa e depois proximidade; atendimento parcial fica depois. A distância usada na sugestão é aproximada em linha reta, distinta da rota pelas ruas.
- Rotas da central e mapa nativo no app. Google Maps/Waze são abertos por escolha do entregador para orientação por voz.
- Itinerário compartilhado de várias paradas por turno. Central e entregador podem reordenar, com persistência, proteção contra edição simultânea e atualização por SignalR. Novas viagens entram no fim e concluídas/retiradas saem da lista. [Regras e limites](mapa-operacao.md#itinerário-com-várias-paradas--09122026).
- App com acesso salvo, turno, carga, pedidos, registro local de início/confirmação e recuperação de reenvios sem duplicar os efeitos operacionais. Contexto revogado ou alterado continua protegido.
- Avisos de nova atribuição, retirada e mudança de itinerário pelo SignalR existente, com notificações locais do Android e toque para consultar a operação atual. O sino controla a permissão e o canal de som. [Funcionamento](../src/mobile/README.md#avisos-da-operação--09122026).
- Produtos comuns vendidos por unidade, sem recolhimento ou pendência de recipiente, com preço próprio e suporte a estoque/carga, transferência, pedidos mistos e entrega parcial offline. Produtos anteriores permanecem Com Recipiente. [Regras](pedidos.md#produtos-comuns--venda-por-unidade).

Detalhes e regras: [Mapa da Operação](mapa-operacao.md), [Pedidos](pedidos.md), [Recipientes](recipientes.md) e [Aplicativo Flutter](../src/mobile/README.md).

## Decisões Preservadas

1. **SignalR é o caminho principal do GPS.** O app solicita atualizações em intervalo de 2 segundos; o tempo efetivo depende do dispositivo e da disponibilidade do sinal. A API valida o acesso atual, grava a posição e publica para as centrais autorizadas.
2. **HTTP a cada 10 segundos permanece como contingência**, no envio de posição e na atualização da central quando o canal em tempo real está indisponível. Não executar os dois caminhos de forma a duplicar efeitos. Uma posição antiga não pode substituir uma mais recente.
3. **Manter validação e persistência atuais.** Não implementar agora hash/status de autorização enviado pelo app como substituto da verificação do servidor. Redis/cache de autorização e alteração da frequência de gravação permanecem possibilidades a avaliar com medições e garantia de revogação de acesso.
4. **Continuar com a stack atual no piloto.** O teste local aprovado não justifica, por si só, introduzir Kubernetes ou definir capacidade máxima. O dimensionamento será confirmado na infraestrutura pretendida, com histórico e carga representativos.
5. **Manter Geoapify no piloto**, com a separação dos provedores já desenvolvida. Migração futura para Google Maps continua possível e não foi executada neste ponto.
6. **Mudanças autorizadas na porta do cliente continuam permitidas.** Pagamento ou devolução posterior dependem das autorizações do cliente preservadas no pedido, mesmo quando o planejamento inicial previa receber/recolher tudo. Não presumir quitação pela condição comercial cadastrada.
7. **Avisos apenas enquanto o app e a conexão estiverem ativos**, inclusive em segundo plano. O usuário escolheu seguir sem Firebase/push para processo encerrado. O Android pode suspender o app ou a rede; reconexão recupera os dados atuais, sem fila, histórico ou reprodução de avisos perdidos.

## Evidências de Validação

| Revisão | Resultado e Referência |
| --- | --- |
| Operação integrada | 70 testes de API, 92 testes Flutter, cenário Flutter/API/PostgreSQL real em banco temporário, oito fluxos distintos de navegador e seis testes unitários web aprovados. O cenário integrado perdeu a resposta já gravada, reiniciou offline e recuperou sem duplicação. [Histórico do desenvolvimento](desenvolvimento.md#revisão-do-fluxo-da-central-ao-app--09122026) |
| Banco | 93 cenários selecionados aprovados. Migration aplicada localmente com backup e comparação das 35 tabelas de dados. 138 índices, 70 FKs apoiadas e 44 checks; 28 tabelas com RLS forçado. [Relatório do banco](revisao-banco-2026-12-09.md) |
| Carga | 100 empresas, 100 centrais e 300 entregadores simulados, 150 posições/s no SignalR, 33.450 posições aceitas, 400 ciclos de pedido e 400 reenvios de confirmação. Contingência, reconexão e isolamento aprovados. [Relatório de carga](resultado-teste-carga-2026-12-09.md) |
| Itinerário compartilhado | 216 testes de API, 97 testes Flutter, seis testes unitários web, dois fluxos de navegador e um teste nativo de mapa aprovados. Migração aditiva aplicada com backup e comparação dos dados anteriores. [Histórico](desenvolvimento.md#itinerário-compartilhado--09122026) |
| Avisos no app | 22 testes selecionados de API aprovados. Suíte Flutter com 104 testes e três cenários opcionais ignorados; oito testes focados aprovados após o último ajuste de navegação e análise estática limpa. No emulador, notificação em primeiro/segundo plano, toque real na gaveta do Android e limpeza por contexto aprovados. Não houve teste em aparelho físico nem repetição do cenário de 100 empresas. [Detalhes](../src/mobile/README.md#avisos-da-operação--09122026) |
| Produtos comuns | Suíte de 220 testes da API e um teste adicional de transferência aprovados; 108 testes Flutter, análise estática, sete testes unitários web e três fluxos distintos de navegador aprovados. Migration ensaiada e aplicada com backups/comparação dos dados anteriores, sem divergências. APK normal atualizado no emulador. [Histórico](desenvolvimento.md#produtos-comuns-e-pedidos-mistos--09122026) |

Os números de testes pertencem às execuções e seleções descritas nos respectivos relatórios. Não somar os totais como se fossem testes distintos, nem interpretá-los como uma execução única de toda a suíte do produto.

No teste de carga, o GPS teve p95 de **29,8 ms** isoladamente e **199,2 ms** com pedidos simultâneos; o ciclo de pedido teve p95 de **2,88 s**. Houve picos de **2,41 s no GPS** e **4,89 s no ciclo**. A etapa combinada aumentou o uso de CPU e conexões do banco. Todas as verificações de acesso continuaram habilitadas; não foi necessário modificar as regras ou a arquitetura para o cenário passar.

A [evidência consolidada em JSON](evidencias/carga-2026-12-09.json) preserva métricas por etapa, máquina, critérios, recursos agregados, integridade, isolamento, reconexão e SHA-256 dos nove artefatos originais. Não contém tokens, credenciais, registros de clientes ou identificadores dos participantes fictícios. Os logs e amostras completos permanecem localmente em `work/load-test-20261209-170719-full/`, ignorados pelo Git.

## Pendências para a Próxima Validação

- **Celular Android físico:** GPS em primeiro/segundo plano, tela bloqueada, restrições de bateria, alternância Wi-Fi/rede móvel, desconexão/reconexão e navegação externa. Só havia emulador conectado nesta execução.
- **Infraestrutura de hospedagem:** repetir o mesmo cenário em ambiente separado, próximo do pretendido para o piloto, registrando os recursos e a configuração efetivos.
- **Histórico e duração:** aumentar o volume histórico e manter carga por período prolongado; o teste atual programou 280 segundos de carga e não buscou saturação.
- **Picos de latência:** investigar tempo por consulta, espera do pool e pausas do runtime antes de atribuir os picos a um único mecanismo ou adotar cache.
- **Cobertura adicional de capacidade:** múltiplos operadores da mesma filial, autenticação atrás do mesmo NAT, negociação/cookies dos navegadores, renderização das interfaces e limites dos serviços externos precisam de cenários próprios.

Essas são pendências técnicas registradas. O itinerário compartilhado foi implementado posteriormente nesta mesma data; sua validação e migração estão registradas no [histórico do desenvolvimento](desenvolvimento.md#itinerário-compartilhado--09122026).

## Repetir e Retomar

```powershell
./scripts/test-load.ps1 -Smoke
./scripts/test-load.ps1
./scripts/test-mobile-flow.ps1
```

Executar contra PostgreSQL de desenvolvimento dedicado, conforme os guias, com as portas temporárias livres. Os scripts criam bancos/papéis exclusivos e não devem ser apontados para produção. Consultar [Testes de Carga](testes-carga.md) para o método e as metas.

O checkpoint anterior é `checkpoint/mapa-operacao-2026-12-09`, commit `4f6cf56f0f96e4631b7d7423ab5b20ad8972e48c`. As evoluções de rotas, revisões, simulador de carga e este registro estão na árvore de trabalho posterior ao checkpoint. Este registro não cria um novo commit, tag ou backup do banco.
