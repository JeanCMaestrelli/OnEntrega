# Testes de Carga da Operação

O simulador em `tests/OnEntrega.LoadTests` exercita a API HTTPS, o SignalR por WebSocket e o PostgreSQL reais, com usuários e empresas fictícios. Ele não altera a base de desenvolvimento nem abre mapas externos.

## Executar

Com o PostgreSQL local, `.env` e HTTPS de desenvolvimento configurados:

```powershell
./scripts/test-load.ps1 -Smoke
./scripts/test-load.ps1
```

O primeiro comando faz um ensaio com duas empresas. O segundo cria 100 empresas, 100 operadores e 300 entregadores. Cada empresa tem uma filial, três veículos, três turnos abertos, carga em posse, um produto, um cliente e seis pedidos iniciais, sendo três atribuídos e três aguardando. A preparação usa os endpoints normais; somente a criação das identidades iniciais utiliza o helper da fixture, com Identity e hash de senha reais.

O host é compilado em Release e usa Kestrel na porta 7245. O gerador de carga roda em outro processo. O banco e o papel limitados são gerados pela `AccessFixture`, com migrations, constraints e RLS, e removidos no encerramento. O pool tem limite explícito de 60 conexões, reservando espaço no PostgreSQL local, cujo limite deve ser conferido antes de repetir o teste. Esta configuração do teste não modifica a configuração da API de desenvolvimento.

As verificações de usuário, empresa, filial, turno e permissões, a persistência do GPS e a autorização dos destinatários permanecem habilitadas. Nenhum cache de autorização é introduzido. As posições fictícias são marcadas como simuladas. O teste não faz geocodificação, cálculo de rotas nem chamadas ao Geoapify, Google Maps ou Waze.

## Cenário Completo

As 400 conexões são abertas antes das etapas. A rampa aumenta o número de entregadores que enviam posições, mantendo as demais conexões abertas.

| Etapa | Empresas Ativas | Entregadores Enviando | Duração | Comportamento |
| --- | ---: | ---: | ---: | --- |
| Aquecimento | 10 | 30 | 20 s | GPS a cada 2 s |
| Rampa | 25 | 75 | 20 s | GPS a cada 2 s |
| GPS | 100 | 300 | 120 s | 150 posições/s |
| GPS e operação | 100 | 300 | 60 s | GPS e um ciclo de pedido por empresa a cada 15 s |
| Contingência HTTP | 100 | 300 | 30 s | Conexões fechadas; GPS e consulta do mapa a cada 10 s |
| SignalR recuperado | 100 | 300 | 30 s | Reabertura dos 400 sockets e retorno ao GPS a cada 2 s |

Cada ciclo cria um pedido, consulta os entregadores disponíveis, atribui, inicia e conclui a entrega com pagamento e recolhimento do vazio. Repete a mesma confirmação com o mesmo identificador de operação e confere o resultado final, sem duplicar a viagem ou o valor. Consulta também o mapa. Cada empresa executa seus ciclos sequencialmente; as empresas operam em paralelo. Esse perfil não representa todas as possíveis disputas de edição entre operadores da mesma filial.

Os envios têm horários distribuídos dentro do intervalo, com registro do atraso do gerador. O gerador não reduz silenciosamente a quantidade de posições quando uma resposta demora: o atraso das próximas posições aparece nas métricas. Na contingência, também reenvia uma posição anterior para cada entregador e verifica que ela não substitui a posição nova.

Cada central confere empresa, filial e turno de todos os eventos recebidos. Há ainda 200 tentativas de consultar mapa ou canal de GPS de outra empresa. A API pode recusar com 403 ou ocultar o recurso com 404, conforme o endpoint. Ao final, são conferidos os três entregadores de cada empresa, posições, carga não negativa e conservação de cheios/vazios.

## Métricas e Critérios

- `gpsAck`: envio até a confirmação da API, incluindo validação, gravação e publicação.
- `gpsToMap`: envio até o evento correspondente ser recebido e decodificado pela central simulada. Não inclui a obtenção do GPS pelo Android nem a renderização de pixels no navegador.
- `scheduleLag`: diferença entre o horário programado e o envio efetivo; atrasos superiores ao intervalo são falhas do cenário.
- `mapSnapshot`: duração da consulta HTTP do mapa.
- `snapshotGpsAge`: idade da posição encontrada numa consulta de contingência. Com consultas e envios independentes a cada 10 s, ela naturalmente é maior que a latência do SignalR.
- `orderCycle`: duração do ciclo completo com oito requisições HTTP.
- Contadores de erros, posições aceitas, eventos recebidos, reenvios antigos recusados, ciclos concluídos e vazamento entre empresas.
- Amostras a cada 2 s de CPU/memória da API, thread pool, comandos EF e estatísticas do banco temporário. O tempo de comando EF mede execução até a entrega do resultado inicial, não todo o tempo de materialização de objetos.

A correção exige todas as posições novas aceitas, todos os eventos correspondentes recebidos durante SignalR e zero erros, vazamentos ou regressões. As metas locais de latência são p95 de até 1.000 ms para GPS e consulta do mapa e até 3.000 ms para o ciclo completo. O resultado de correção e o atendimento dessas metas são registrados separadamente em `outcome.json`.

Os rollbacks em `pg_stat_database` não são automaticamente falhas: verificações de acesso e leituras abrem transações que terminam sem commit. Devem ser avaliados junto de erros HTTP/hub, falhas EF, deadlocks e integridade. A medição de comandos usa um interceptor apenas no host do teste, sem registrar parâmetros SQL ou credenciais.

## Artefatos e Limites

Os arquivos ficam em um novo `work/load-test-<data-hora>-<modo>/`, ignorado pelo Git: resultados por etapa, amostras do servidor, integridade, isolamento, reconexão, máquina e logs. O manifesto com tokens de teste existe somente durante a execução e é apagado no encerramento. Não copiar credenciais ou certificados para relatórios.

O cenário usa conexões autenticadas Bearer e o protocolo JSON real do SignalR sobre WebSocket direto. Não simula o DOM da central, cookies/CSRF/negociação de cada navegador, Long Polling do SignalR, todos os fluxos Flutter ou a autonomia de bateria. A contingência de 10 s é o polling HTTP implementado pelo produto, não o transporte Long Polling do SignalR. A preparação distribui os IPs de login fictícios; um pico de autenticação atrás de um mesmo NAT precisa de cenário específico, preservando o limitador de autenticação.

API, gerador, serviços de desenvolvimento e PostgreSQL compartilham o computador. A medição não substitui uma execução em infraestrutura semelhante à hospedagem, histórico volumoso, teste prolongado, limite de saturação, internet móvel ou celulares físicos. O cenário não estabelece um número máximo de empresas suportadas.

Referências: [diagnóstico do ASP.NET Core SignalR](https://learn.microsoft.com/en-us/aspnet/core/signalr/diagnostics?view=aspnetcore-10.0), [estatísticas do PostgreSQL 18](https://www.postgresql.org/docs/18/monitoring-stats.html).
