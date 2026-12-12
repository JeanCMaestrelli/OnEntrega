# OnEntrega

Plataforma SaaS multitenant para distribuidores de gás, água e produtos vendidos por unidade coordenarem pedidos, estoques nos veículos, entregas e abastecimento dos motoboys por uma caminhonete.

## Tecnologias definidas

- Backend: ASP.NET Core com API REST em C#, usando .NET 10 LTS.
- Banco central: PostgreSQL.
- Central web: Vue.
- Aplicativo dos entregadores: Flutter/Dart, com registro de entregas sem internet e sincronização posterior.
- Mapas do piloto: MapLibre + OpenFreeMap, com Geoapify para rotas e geocodificação. A integração mantém a separação dos provedores para uma possível migração para Google Maps, conforme a [decisão de arquitetura](docs/arquitetura-backend-v1.md#81-mapas-rotas-e-migração-de-provedor).

## Documentação

Publicação e versões: [GitHub Actions, GHCR e Easypanel](docs/publicacao-easypanel.md).

1. [Especificação funcional da primeira versão](docs/especificacao-v1.md): decisões acordadas, escopo, fluxos, telas e cenários de aceite.
2. [Modelo de dados inicial](docs/modelo-dados-v1.md): entidades, relacionamentos, integridade e propostas ainda abertas.
3. [Arquitetura inicial do backend](docs/arquitetura-backend-v1.md): organização da solução, isolamento, transações, API e sincronização.
4. [Execução e implementação atual](docs/desenvolvimento.md): ambiente local, migrations, autenticação, endpoints e testes.
5. [Central web em Vue](docs/central-web.md): telas disponíveis, desenvolvimento, build e testes de navegador.
6. [Checkpoint e revisão de segurança de 26/11/2026](docs/revisao-seguranca-2026-11-26.md): isolamento entre empresas, correções, validação e cópia de segurança verificada.
7. [Revisão de índices, constraints e JSON de 26/11/2026](docs/revisao-banco-2026-11-26.md): planos medidos com RLS, melhorias de consulta e integridade e análise do histórico JSON.
8. [Estado do projeto e decisões de 09/12/2026](docs/estado-projeto-2026-12-09.md): ponto de retomada, funcionalidades disponíveis, decisões preservadas e validações pendentes.
9. [Mapa da Operação](docs/mapa-operacao.md): GPS, SignalR, contingência, destinos e rotas.
10. [Revisão do banco de 09/12/2026](docs/revisao-banco-2026-12-09.md): índices e constraints da operação, ensaios e migration aplicada.
11. [Testes de carga](docs/testes-carga.md) e [resultado de 09/12/2026](docs/resultado-teste-carga-2026-12-09.md): cenário reproduzível de 100 empresas, métricas, evidências e limites.
12. [Revisão para o piloto de 11/12/2026](docs/revisao-piloto-2026-12-11.md): segurança, sessões, proxy reverso, recuperação do banco e preparação para VPS com Docker e Caddy.

## Situação

Backend e primeira etapa da central Vue implementados: autenticação, seleção de empresa, visão geral, administração de empresas e acessos, unidades, equipe, veículos por filial, clientes com endereços, autorizações independentes para pagamento e devolução posterior e extrato de recipientes por filial (pendências manuais e devoluções integradas aos vazios da base), catálogo único com preços por modalidade e estoque na base de cada filial, com cheios/vazios e histórico de entradas, saídas e contagens. A central também possui cadastro e fila de pedidos por filial, com modalidades, preços/endereço preservados, edição de pendentes, cancelamento e histórico de versões. As telas usam a API real e respeitam os perfis e unidades autorizadas. Há migrations PostgreSQL com Row-Level Security, testes de integração com credencial limitada e testes de navegador.

A [base Android em Flutter](src/mobile/README.md) possui login por celular, acesso salvo sem guardar a senha, seleção de empresa/filial, turno operacional, carga e viagens atribuídas usando a API real. O entregador inicia com carga insuficiente e confirma apenas as quantidades efetivamente entregues. Uma entrega parcial prepara a próxima viagem com o saldo; o pedido permanece Em Entrega até completar todos os itens. A central pode redistribuir viagens ainda não iniciadas entre entregadores da mesma filial, registrar reposições pela base ou entre veículos e conferir o encerramento do turno. Cada pessoa e veículo possuem somente um turno ativo. Inícios e confirmações são persistidos antes do sucesso local e sincronizados sem duplicar carga, recebimentos ou pendências de recipientes. A central registra recebimentos posteriores dos débitos financeiros. Nenhum saldo inicial é presumido.

O mapa acompanha o GPS por SignalR, com envio solicitado a cada 2 segundos e contingência HTTP de 10 segundos. A central cria e atribui pedidos na coluna lateral e exibe rotas; o app mostra o percurso e oferece Google Maps/Waze para orientação por voz. A simulação local com 100 empresas, 300 entregadores e 100 centrais passou; a validação em celulares físicos e na infraestrutura de hospedagem permanece pendente. Consulte o [registro consolidado](docs/estado-projeto-2026-12-09.md) para resultados, decisões e limites.

A tela **Financeiro** demonstra vendas efetivamente entregues, recebimentos na entrega e na central e saldo a receber na data selecionada. Permite filial ou todas as filiais autorizadas, filtros por dia/semana/mês/ano/período personalizado, gráfico, formas de pagamento e detalhamento dos pedidos pendentes.

## Executar localmente (PowerShell)

```powershell
.\scripts\initialize-local.ps1
.\scripts\migrate-local.ps1
Push-Location src/web
npm ci
npm run build
Pop-Location
.\scripts\run-backend.ps1
```

Requer Docker Desktop iniciado, SDK indicado em `global.json` e Node.js 22.12 ou superior compatível com Vite. O script `dotnet.ps1` usa o SDK local em `.tools/dotnet` quando disponível. A central e a API ficam em `https://localhost:7241`; OpenAPI em `/openapi/v1.json` no ambiente de desenvolvimento. A API cria o administrador inicial a partir da configuração de bootstrap, sem senha padrão. No Windows, configurar uma vez com `.\scripts\configure-platform-admin.ps1 -Email 'administrador@seu-dominio.com' -GeneratePassword`; o guia detalha o armazenamento protegido e o uso em produção.

Para editar o Vue com recarga automática, mantenha a API aberta e execute `.\scripts\run-web.ps1` em outro terminal. A central de desenvolvimento fica em `https://localhost:5173`.

O controle manual de recipientes com clientes está detalhado em [Extrato de Recipientes](docs/recipientes.md). A confirmação de entrega também gera automaticamente as pendências de recipientes não recolhidos, respeitando a autorização preservada no pedido.

O fluxo de cadastro, fila, distribuição por viagens, confirmação parcial e pendências de carga está em [Pedidos na Central](docs/pedidos.md). Um pedido pode ser atendido em várias viagens do mesmo entregador ou por entregadores diferentes da mesma filial. Pagamentos e recipientes pendentes são registrados conforme as quantidades efetivamente entregues.

Com a API e um emulador Android iniciados, executar `.\scripts\run-mobile.ps1` para abrir o aplicativo. Além do login e seleção de empresa/filial, ele abre turnos com veículo e solicita fechamento, conferido pela central em **Turnos Operacionais**. O [guia do aplicativo](src/mobile/README.md) descreve requisitos, HTTPS local, testes e limitações deste recorte.
