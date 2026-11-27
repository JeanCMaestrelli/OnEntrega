# OnEntrega

Plataforma SaaS multitenant para distribuidores de gás e água coordenarem pedidos, estoques nos veículos, entregas e abastecimento dos motoboys por uma caminhonete.

## Tecnologias definidas

- Backend: ASP.NET Core com API REST em C#, usando .NET 10 LTS.
- Banco central: PostgreSQL.
- Central web: Vue.
- Aplicativo dos entregadores: Flutter/Dart, com registro de entregas sem internet e sincronização posterior.
- Mapas planejados para o piloto: MapLibre + OpenFreeMap, com Geoapify para rotas e geocodificação. A integração deverá permitir migração para Google Maps, conforme a [decisão de arquitetura](docs/arquitetura-backend-v1.md#81-mapas-rotas-e-migração-de-provedor).

## Documentação

1. [Especificação funcional da primeira versão](docs/especificacao-v1.md): decisões acordadas, escopo, fluxos, telas e cenários de aceite.
2. [Modelo de dados inicial](docs/modelo-dados-v1.md): entidades, relacionamentos, integridade e propostas ainda abertas.
3. [Arquitetura inicial do backend](docs/arquitetura-backend-v1.md): organização da solução, isolamento, transações, API e sincronização.
4. [Execução e implementação atual](docs/desenvolvimento.md): ambiente local, migrations, autenticação, endpoints e testes.
5. [Central web em Vue](docs/central-web.md): telas disponíveis, desenvolvimento, build e testes de navegador.
6. [Checkpoint e revisão de segurança de 26/11/2026](docs/revisao-seguranca-2026-11-26.md): isolamento entre empresas, correções, validação e cópia de segurança verificada.
7. [Revisão de índices, constraints e JSON de 26/11/2026](docs/revisao-banco-2026-11-26.md): planos medidos com RLS, melhorias de consulta e integridade e análise do histórico JSON.

## Situação

Backend e primeira etapa da central Vue implementados: autenticação, seleção de empresa, visão geral, administração de empresas e acessos, unidades, equipe, veículos por filial, clientes com endereços, autorizações independentes para pagamento e devolução posterior e extrato de recipientes por filial (pendências manuais e devoluções integradas aos vazios da base), catálogo único com preços por modalidade e estoque na base de cada filial, com cheios/vazios e histórico de entradas, saídas e contagens. A central também possui cadastro e fila de pedidos por filial, com modalidades, preços/endereço preservados, edição de pendentes, cancelamento e histórico de versões. As telas usam a API real e respeitam os perfis e unidades autorizadas. Há migrations PostgreSQL com Row-Level Security, testes de integração com credencial limitada e testes de navegador.

A [base Android em Flutter](src/mobile/README.md) possui login por celular, seleção de empresa/filial e confirmação de acesso usando a API real, com desenvolvimento inicial no emulador. Turnos operacionais, distribuição/confirmação de pedidos, reservas, cargas/estoque nos veículos e transferências, extrato/recebimentos dos clientes, persistência/sincronização de entregas e assinaturas ainda não estão implementados. O estoque entregue nesta etapa corresponde à base de cada filial; nenhum saldo inicial é presumido. O desenho completo permanece nos documentos, com propostas e decisões pendentes identificadas.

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

Requer Docker Desktop iniciado, SDK indicado em `global.json` e Node.js 22.12 ou superior compatível com Vite. O script `dotnet.ps1` usa o SDK local em `.tools/dotnet` quando disponível. A central e a API ficam em `https://localhost:7241`; OpenAPI em `/openapi/v1.json` no ambiente de desenvolvimento. A API cria o administrador inicial a partir da configuração de bootstrap, sem senha padrão. No Windows, configurar uma vez com `.\scripts\configure-platform-admin.ps1 -Email 'contato@example.invalid' -GeneratePassword`; o guia detalha o armazenamento protegido e o uso em produção.

Para editar o Vue com recarga automática, mantenha a API aberta e execute `.\scripts\run-web.ps1` em outro terminal. A central de desenvolvimento fica em `https://localhost:5173`.

O controle manual de recipientes com clientes está detalhado em [Extrato de Recipientes](docs/recipientes.md). A integração automática com pedidos, entregas e recolhimentos em veículos permanece para os próximos módulos.

O recorte de cadastro e fila está em [Pedidos na Central](docs/pedidos.md). Distribuição, reservas, entregas e consolidação de débitos/recipientes dependem dos próximos módulos.

Com a API e um emulador Android iniciados, executar `.\scripts\run-mobile.ps1` para abrir o aplicativo. Além do login e seleção de empresa/filial, ele abre turnos com veículo e solicita fechamento, conferido pela central em **Turnos Operacionais**. O [guia do aplicativo](src/mobile/README.md) descreve requisitos, HTTPS local, testes e limitações deste recorte.
