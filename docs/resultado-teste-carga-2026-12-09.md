# Resultado do Teste de Carga — 09/12/2026

A execução local sustentou 100 empresas, 100 centrais e 300 entregadores simulados, com 150 posições por segundo nas etapas de SignalR. A correção e as metas de p95 definidas para este cenário foram atendidas. Houve picos de latência e crescimento de utilização do banco durante as entregas simultâneas; esses resultados não estabelecem a capacidade máxima nem o dimensionamento da hospedagem.

## Ambiente e Método

- Windows, Intel Core i5-12500H, 12 núcleos/16 processadores lógicos e aproximadamente 24 GB de RAM.
- API .NET 10 compilada em Release, Kestrel HTTPS na porta 7245 e gerador em outro processo. Ambos compartilham o computador com os serviços locais e o PostgreSQL 18.7 em Docker.
- PostgreSQL com `max_connections=100`; papel limitado do teste com pool máximo de 60 conexões. As 28 tabelas com RLS forçado, constraints e verificações de acesso foram preservadas.
- 100 empresas no cenário, cada uma com um operador e três entregadores autenticados, totalizando 400 conexões WebSocket. A fixture também cria suas duas empresas de controle, fora da carga.
- Um cliente e produto fictícios por empresa, 300 veículos/turnos e 600 pedidos iniciais. Durante a etapa combinada foram criados e concluídos mais 400 pedidos.
- Banco e papel exclusivos, gerados e removidos automaticamente. Nenhuma chamada ao Geoapify ou outro serviço de mapas; nenhum pedido, pagamento ou carga da base de desenvolvimento foi utilizado.

Foi executado primeiro um ensaio com duas empresas. O teste completo utilizou os endpoints e o protocolo JSON reais do SignalR, com validação de acesso e gravação de GPS em cada atualização. Não houve introdução de cache de autorização ou alteração das regras do produto.

O método, os comandos e os limites estão em [Testes de Carga da Operação](testes-carga.md). A carga programada durou 280 segundos, além de preparação, conexões, drenagem dos eventos e verificação final. Esta foi uma execução curta de carga, sem busca do limite de saturação ou teste prolongado de estabilidade.

## Posições e Comunicação

| Etapa | Posições Novas Aceitas | Eventos Recebidos | GPS até a Central p95 | GPS até a Central p99 |
| --- | ---: | ---: | ---: | ---: |
| Aquecimento, 10 empresas | 300/300 | 300/300 | 45,2 ms | 57,2 ms |
| Rampa, 25 empresas | 750/750 | 750/750 | 35,4 ms | 41,1 ms |
| GPS, 100 empresas | 18.000/18.000 | 18.000/18.000 | 29,8 ms | 33,2 ms |
| GPS e operação, 100 empresas | 9.000/9.000 | 9.000/9.000 | 199,2 ms | 362,3 ms |
| Contingência HTTP, 100 empresas | 900/900 | Consulta HTTP | — | — |
| SignalR recuperado, 100 empresas | 4.500/4.500 | 4.500/4.500 | 30,2 ms | 38,8 ms |

Total: **33.450 posições novas aceitas** e **32.550 eventos correspondentes recebidos** nas etapas com SignalR. As 900 posições da contingência foram gravadas e consultadas por HTTP, sem socket de central aberto. Não houve erro HTTP/hub, posição nova rejeitada, evento perdido ou evento de outra empresa/filial/turno nos contadores do cenário.

Na contingência, as 300 consultas do mapa tiveram p95 de **43,6 ms**. A confirmação HTTP do GPS teve p95 de **29,3 ms**. Foram reenviadas mais 300 posições antigas, todas recusadas como atualização, preservando a posição recente. A idade da posição encontrada pelo polling teve p95 de **9,88 s** e máximo de **10,03 s**, compatíveis com consultas e envios independentes a cada 10 segundos. Essa idade não é a duração da requisição HTTP.

As 400 conexões foram reabertas em **1,50 s**, em lotes com até oito empresas conectando ao mesmo tempo. Os 4.500 eventos seguintes chegaram normalmente. Isso mede a reconexão direta ao host local; não mede a resolução de uma indisponibilidade do servidor nem os tempos de espera automáticos de todos os clientes reais.

As latências são medidas do envio pelo gerador até a recepção/decodificação pela central simulada. Não incluem os até 2 segundos entre capturas do GPS, aquisição do sinal pelo Android, internet móvel ou renderização do marcador pelo navegador.

## Pedidos e Integridade

Foram concluídos **400 ciclos**, com oito requisições HTTP cada: criar pedido, consultar opções de entregadores, atribuir, iniciar, confirmar, repetir a confirmação, conferir detalhes e consultar o mapa. Foram 3.200 requisições nessa etapa, além do GPS. O reenvio usou o mesmo identificador de operação; o resultado permaneceu com uma viagem e R$ 120,00 entregues/recebidos por pedido.

| Medida na Etapa Combinada | p95 | p99 | Máximo |
| --- | ---: | ---: | ---: |
| GPS até a central | 199,2 ms | 362,3 ms | 2.408,1 ms |
| Criar pedido | 387,1 ms | 2.348,9 ms | 2.364,0 ms |
| Consultar opções de atribuição | 330,0 ms | 357,9 ms | 378,4 ms |
| Atribuir pedido | 502,4 ms | 546,6 ms | 553,9 ms |
| Iniciar entrega | 526,8 ms | 2.456,6 ms | 2.531,2 ms |
| Confirmar entrega | 551,2 ms | 599,2 ms | 2.448,2 ms |
| Reenviar confirmação | 381,8 ms | 434,8 ms | 445,5 ms |
| Consultar mapa | 292,6 ms | 339,2 ms | 351,4 ms |
| Ciclo completo | 2.875,1 ms | 4.873,3 ms | 4.892,1 ms |

A média do ciclo completo foi **1,03 s**. O p95 ficou dentro da meta de 3 s, com margem pequena. O máximo de GPS na etapa sem operações também teve um pico de **2,08 s**, apesar do p99 de 33,2 ms. Portanto, não é correto tratar 30 ms como garantia para todas as atualizações.

As 200 tentativas de acessar mapa ou canal de GPS de outra empresa foram recusadas. A verificação final encontrou os 300 turnos com posição e carga válida: **149.600 cheios e 400 vazios**, conservando as 150.000 unidades inicialmente carregadas. Permaneceram 300 cheios reservados para os pedidos iniciais atribuídos, que não participaram das entregas. Nenhum saldo negativo ou reserva maior que a carga foi encontrado.

## Recursos e Pontos de Atenção

| Etapa | CPU Média da API, 100% = Um Núcleo Lógico | Memória da API, Maior Amostra | Comandos EF/s, Aproximados | Sessões no Banco, Maior Amostra |
| --- | ---: | ---: | ---: | ---: |
| GPS, 100 empresas | 90,3% | 273,9 MiB | 2.550 | 16 |
| GPS e operação | 148,1% | 339,8 MiB | 3.702 | 61 |
| Contingência HTTP | 21,7% | 336,4 MiB | 412 | 61 |
| SignalR recuperado | 92,9% | 286,3 MiB | 2.490 | 60 |

As estatísticas consideram diferenças entre amostras dentro de cada etapa. Sessões incluem conexões ociosas, a conexão de estatísticas e a administrativa da fixture; o máximo observado não significa esse número de consultas executando simultaneamente. O banco preserva conexões abertas no pool após um pico.

Na etapa de GPS isolado, foram observados aproximadamente **17 comandos EF por posição**, incluindo verificações, gravação e autorização do destinatário. O cenário sustentou esse trabalho com uma central por empresa. Na etapa combinada, a taxa inclui também os comandos dos pedidos; a razão por posição não deve ser interpretada como custo exclusivo do GPS.

Não foram observados erros de comandos EF, deadlocks ou sessões esperando locks nas amostras de 2 segundos. Isso não exclui esperas curtas entre amostras. A fila do thread pool teve máximo amostrado de uma tarefa. Nas amostras adicionais do Docker, o PostgreSQL chegou a **494,37% de CPU** e **625,1 MiB** de memória durante o pico combinado. Esses valores e o crescimento das sessões mostram que pedidos simultâneos aumentam substancialmente a demanda sobre o banco.

Não foi feita uma investigação de causa por consulta, espera do pool ou pausa do runtime para explicar os picos individuais de 2–5 segundos. Os dados ainda não permitem atribuí-los exclusivamente à validação do GPS, à persistência, ao pool ou ao ambiente compartilhado. A próxima avaliação de capacidade deve repetir esse perfil na infraestrutura pretendida, com histórico maior e duração prolongada, medindo também essas esperas. Não foi necessário alterar o produto para o teste passar.

## Encerramento e Artefatos

Execução completa: `work/load-test-20261209-170719-full/`. Ensaio aprovado: `work/load-test-20261209-170525-smoke/`. Os arquivos estão ignorados pelo Git e incluem `results.json`, `outcome.json`, `server-samples.jsonl`, `resource-samples.jsonl`, `analysis.json`, `integrity.json`, `isolation.json`, `reconnect.json`, máquina e logs.

Para consulta futura mesmo sem os arquivos de `work/`, a [evidência consolidada em JSON](evidencias/carga-2026-12-09.json) preserva as métricas de todas as etapas, ambiente, integridade agregada, reconexão, critérios e hashes SHA-256 dos nove arquivos originais. Essa cópia não contém tokens, credenciais ou identificadores dos participantes. O [registro do projeto](estado-projeto-2026-12-09.md) reúne as decisões e as pendências de validação.

O manifesto temporário com tokens foi removido. A conferência de encerramento encontrou zero bancos `onentrega_test_*` e zero papéis `test_app_*`. A base original permaneceu com 29 migrations, API saudável em 7241 e central respondendo HTTP 200 em 5173.

Os dois testes existentes de regressão selecionados também passaram após a execução: GPS do app com contingência monotônica e transmissão somente à empresa/filial autorizada. Eles conferem que as opções adicionadas à fixture para porta e instrumentação mantiveram o caminho padrão dos testes de integração.

Não havia celular físico conectado; somente `emulator-5554`. O ensaio não executou 400 interfaces Flutter/navegadores nem validou bateria, fabricante, tela bloqueada ou redes móveis em aparelho físico. Essas verificações continuam pendentes.
