# OnEntrega — Central web

## O que está pronto

Interface Vue 3, TypeScript, Vue Router e Vite conectada à API .NET 10 e PostgreSQL. Usa componentes próprios, ícones Lucide e fonte Manrope servida localmente, sem dependências visuais de CDNs.

| Tela | Funcionamento |
| --- | --- |
| Entrada | Login por celular e senha na central, e por e-mail e senha na administração da plataforma |
| Seleção de empresa | Mostra apenas vínculos ativos do usuário e permite atualizar os acessos |
| Visão Geral | Painel operacional por filial: situação dos pedidos, entregas parciais, entregadores com turno aberto, conferências, pagamentos e recipientes pendentes; atalhos filtrados e acesso discreto |
| Financeiro | Demonstrativo de vendas efetivamente entregues, recebimentos e saldo a receber por filial/período, com gráfico e detalhamento paginado |
| Unidades | Busca, cadastro, edição e recuperação explícita de conflito de versão |
| Equipe e acessos | Cadastra funcionários com celular/senha pela própria central; vincula contas existentes, edita nome/perfil/unidades e revoga acesso com confirmação |
| Veículos | Cadastro e edição de nome, placa, tipo, filial e situação; busca, filtros e recuperação de conflito de versão |
| Turnos Operacionais | Consulta por filial, entregador/veículo e situação; solicitação de fechamento pelo administrador, conferência manual e encerramento, com versão e histórico de auditoria |
| Clientes | Cadastro por empresa com telefone, vários endereços, autorizações independentes de pagamento/devolução posterior, situação, pesquisa paginada e edição com versão; extrato de recipientes por filial |
| Pedidos | Fila por filial, cadastro com preços e endereço preservados, atribuição em várias viagens, entregas parciais, pendências financeiras e de recipientes e histórico de versões |
| Plataforma | Lista empresas e identidades; cadastra acesso, empresa, primeira unidade e responsável, com endereço em campos separados e consulta de CEP |
| Minha conta | Botão **Alterar senha**, com senha atual, nova senha e confirmação; após salvar, solicita novo login |

Os cabeçalhos das páginas da Central e da Administração usam o padrão compacto do Mapa da Operação, compartilhado por `PageHeading.vue` e `workspace.css`: título, descrição, ícone, ações e espaçamento reduzidos, com adaptação para celular.

Menu lateral recolhível em celulares, tabelas com rolagem interna, diálogos com foco e fechamento manual somente pelo X ou Cancelar, estados de carregamento, listas vazias e possibilidade de tentar novamente após falha de conexão. Menus e títulos seguem iniciais maiúsculas nas palavras principais. Estoque de base oferece saldos e movimentações; [Pedidos](pedidos.md) documenta a distribuição e as entregas.

Não há dados operacionais simulados no produto. As empresas com endereços e e-mails de teste existem apenas no banco temporário dos testes.

## Visão Geral da Operação

`GET /api/v1/tenants/{tenantId}/overview?unitId=...` agrega os dados da filial autorizada diretamente no banco, mantendo o filtro de empresa, RLS e a validação de acesso à unidade. Sem `unitId`, seleciona uma filial autorizada, priorizando as ativas por nome. Os totais consideram todos os registros, enquanto as prévias ficam limitadas a cinco pedidos em aberto e cinco turnos ativos.

Os pedidos Aguardando, Atribuídos e Em Entrega incluem saldos antigos ainda abertos. Entregues Hoje e cancelados hoje usam o dia de Brasília (`America/Sao_Paulo`) e as datas de conclusão e cancelamento, respectivamente. As quantidades confirmadas nas viagens mostram o progresso das entregas parciais. Entregadores em operação são os que têm turno aberto; turnos aguardando conferência aparecem separadamente.

Cada seção exige sua permissão: `orders.read`, `shifts.read` e, para os saldos financeiros e de recipientes, também `customers.payments.read` ou `customers.containers.read`. Seções sem permissão retornam `null` e não são apresentadas como indicadores zerados. Os saldos pendentes incluem pedidos entregues, usando o mesmo cálculo dos extratos existentes.

A Visão Geral organiza o filtro de filial e a data em uma barra própria. Os cards compactos mostram a situação dos pedidos; pagamentos e recipientes pendentes aparecem logo abaixo, antes das listas de pedidos e turnos. Os painéis operacionais ficam alinhados lado a lado no computador e empilhados em telas estreitas. Os atalhos são agrupados ao final, sempre conforme as permissões do usuário.

Atualização pelo botão Atualizar, com horário da consulta visível. Links de situação e pendências abrem Pedidos com os filtros de filial/situação/pendência; turnos e estoque também preservam a filial selecionada. A lista de pedidos permite consultar os detalhes sem sair do painel. Não há movimentação de estoque, recebimento ou alteração de pedido ao abrir a Visão Geral.

## Financeiro

A tela **Financeiro** é um demonstrativo simples de vendas e recebimentos, sem cadastro de despesas. Exige simultaneamente `orders.read` e `customers.payments.read`, no menu, na navegação e na API. O filtro permite uma filial ou todas as filiais autorizadas, incluindo as inativas para consulta histórica. Dados de outras empresas e unidades sem acesso permanecem inacessíveis.

`GET /api/v1/tenants/{tenantId}/finance?from=2026-12-01&to=2026-12-11&unitId=...&view=sales&page=1&pageSize=20` retorna os totais, agregados diários, recebimentos por forma e uma página de registros. `view` aceita `sales`, `receipts` e `receivables`. Sem `unitId`, agrega somente as filiais autorizadas. A página de registros não limita os totais.

- **Vendas do Período:** soma de `DeliveredAmount` das viagens concluídas no período, pela confirmação da entrega no servidor. Inclui entregas parciais, sem contar novamente produtos em uma viagem seguinte. Pedidos aguardando, atribuições retiradas e quantidades ainda não entregues não constituem vendas. O contador mostra pedidos distintos com entrega, mesmo quando há várias viagens.
- **Recebido no Período:** valores recolhidos na entrega (`PaidAmount`, pela confirmação no servidor) mais recebimentos posteriores na central (`OrderPayments`, por `ReceivedAt`). Pagamentos de vendas antigas pertencem ao período do recebimento. Repetições idempotentes não criam novas entradas. Dinheiro, Pix e cartão mostram valores registrados; não representam conciliação ou liquidação bancária.
- **Saldo a Receber:** valor efetivamente entregue menos todos os recebimentos confirmados até o fim do período. Inclui vendas anteriores, pagamentos parciais e pedidos com entregas ainda em andamento. O saldo anterior é calculado pelo mesmo critério antes do início do período: saldo anterior + vendas − recebimentos = saldo ao final. O detalhamento lista os pedidos/clientes com saldo positivo nessa data. Ao consultar detalhes de um pedido, a modal mostra sua situação atual.

Datas seguem `America/Sao_Paulo`, com início inclusivo e término exclusivo no começo do dia seguinte. Para hoje, o relatório usa um corte fixo no instante da consulta. Os atalhos Hoje, Esta Semana (segunda-feira até hoje), Este Mês e Este Ano terminam na data atual de Brasília. Períodos personalizados aceitam até 366 dias, sem datas futuras. O gráfico usa dias em períodos de até 31 dias e meses para períodos maiores, preservando os limites selecionados. As agregações e a paginação são feitas no PostgreSQL; nenhum histórico completo é carregado no navegador.

## Padrão Visual das Páginas

Central e administração compartilham `workspace.css` e `PageHeading.vue`: ícone contextual, título, descrição e ações da página; o título também orienta a barra superior por `meta.pageTitle`. Navegação, indicadores, filtros, tabelas, estados vazios e seleção de empresas seguem a identidade verde do OnEntrega, com textos legíveis e dados reais limitados às permissões existentes.

No celular, o menu se recolhe e rola internamente, ações e filtros se adaptam à largura disponível e tabelas largas rolam dentro de seus painéis. Os estilos das modais permanecem em `dialogs.css`.

## Padrão Visual das Modais

As modais usam `AppDialog.vue` e o estilo compartilhado `dialogs.css`, com ícones contextuais, cantos arredondados, fundo suave, campos consistentes e confirmações destrutivas identificadas em vermelho. Cabeçalho e rodapé permanecem visíveis; apenas o conteúdo central rola. O fechamento manual continua restrito ao X e a Cancelar, bloqueados durante o salvamento. Esc e clique externo preservam o formulário.

Pedidos agrupam cliente/entrega, condições e itens; os detalhes apresentam cliente e pagamento lado a lado quando há espaço. No catálogo, as três modalidades são comparadas em colunas no computador e empilhadas no celular. Campos monetários, validações, permissões e histórico seguem as regras existentes. A animação de entrada respeita a preferência por movimento reduzido, e título/descrição estão associados à janela para leitores de tela.

## Executar

Requer os serviços e o administrador inicial descritos em [Desenvolvimento](desenvolvimento.md). O ambiente validado usa Node.js 24.11.1 e npm 11.6.2; as versões diretas estão fixadas e há `package-lock.json`.

Instalar e gerar a central, na raiz do repositório:

```powershell
Push-Location src/web
npm ci
npm run build
Pop-Location
.\scripts\run-backend.ps1
```

Abrir `https://localhost:7241/entrar`. O build gera somente arquivos estáticos em `src/backend/OnEntrega.Api/wwwroot`, pasta ignorada pelo Git. A API entrega esses arquivos e suporta os endereços internos do Vue. Rotas desconhecidas de `/api` e `/health` continuam retornando 404.

Para desenvolvimento, manter a API em um terminal e executar em outro:

```powershell
.\scripts\run-web.ps1
```

Abrir `https://localhost:5173`. O Vite encaminha `/api` para a API local em 7241. Os scripts preparam um certificado local em `work/https`. Para registrar esse certificado como confiável no usuário Windows atual, executar na raiz, com PowerShell 7.5 ou superior:

```powershell
.\scripts\trust-local-https.ps1
```

O comando importa somente o certificado público de localhost deste projeto em `Cert:\CurrentUser\Root`. Frontend e backend usam esse mesmo certificado. Depois, recarregar a aba; se o navegador conservar o erro anterior, fechar e reabrir o navegador. Ao renovar o certificado, executar o comando novamente para confiar no novo certificado.

Para distribuir uma versão, executar o build do Vue antes de `dotnet publish` da API. A central compilada e a API devem ser servidas pela mesma origem HTTPS. O proxy do Vite é exclusivo de desenvolvimento.

## Primeiro uso

1. Configurar o administrador da plataforma pelo procedimento documentado; a API cria esse acesso automaticamente na primeira inicialização, sem senha padrão.
2. Entrar em `/adm` e cadastrar o usuário do responsável em **Novo usuário**, na página **Empresas contratantes**.
3. Em **Nova empresa**, informar razão social e nome fantasia, selecionar esse responsável e informar a primeira unidade.
4. O responsável entra na central com celular e senha e pode cadastrar unidades e sua equipe.
5. Em **Adicionar à equipe**, o administrador da empresa informa nome, celular, senha inicial, perfil e unidades autorizadas. Se a pessoa já tem conta, marca **Já possui acesso ao sistema** para vincular o celular sem alterar a senha existente.

Criar uma empresa não libera sua operação para o administrador da plataforma. Contas da plataforma não podem ser escolhidas como responsáveis nem adicionadas às equipes das distribuidoras. A tela de plataforma consulta até 100 identidades existentes nesta etapa; a API já aceita busca por e-mail. Paginação e pesquisa remota devem anteceder o uso dessa tela com uma base maior.

**Razão social** e **Nome fantasia** são obrigatórios nos novos cadastros. O antigo campo “Nome da empresa” passou a se chamar “Nome fantasia” e continua identificando a empresa nos menus e na seleção de empresas. A listagem da plataforma exibe a razão social abaixo do nome fantasia e permite buscar pelos dois nomes. Cadastros anteriores mantêm seu nome e mostram “Razão social não informada” quando esse dado ainda não existe; a migration não cria uma razão social presumida.

Convites, recuperação de senha por e-mail, edição customizada de perfis, reativação de vínculo revogado e desativação de unidade ainda não têm interface nesta etapa. O perfil atribuído a um funcionário pode ser alterado pela edição da equipe. Não há edição de pedidos ou entrega offline na central; o modo offline será parte do aplicativo Flutter.

A troca da própria senha fica em **Alterar senha**, abaixo de **Minha conta** no menu lateral, e também na seleção de empresas. Exige a senha atual e uma nova senha de pelo menos 12 caracteres, com maiúscula, minúscula, número e símbolo. Uma conta já criada no banco não depende do arquivo de bootstrap para entrar ou alterar sua senha.

## Endereço na criação da empresa

O formulário **Nova empresa** pede CEP, rua, número, bairro, cidade e UF da primeira unidade. O CEP recebe máscara e é consultado ao sair do campo, ou pelo botão **Consultar CEP**. A consulta usa o endpoint JSON público do [ViaCEP](https://viacep.com.br/), enviando somente os oito dígitos do CEP, sem cookies da central.

Rua, bairro, cidade e UF são preenchidos quando disponíveis, e permanecem editáveis. O número é informado pela pessoa. CEPs gerais podem retornar apenas município e UF: os campos restantes são preenchidos manualmente. Formato inválido não gera consulta; CEP não encontrado, falha de rede ou tempo de espera excedido mostram uma orientação e permitem completar o endereço manualmente. A busca não verifica a existência de um imóvel ou número.

Uma resposta atrasada não substitui outro CEP nem sobrescreve campos editados durante a consulta. Ao trocar o CEP, os valores da consulta anterior são limpos se não tiverem sido editados manualmente. As consultas pendentes são canceladas ao fechar o formulário.

Os seis campos são gravados separadamente em cada unidade e retornados pela API em `addressDetails`. O texto resumido `address` continua disponível para as listagens e clientes anteriores. O cadastro e a edição das unidades usam os mesmos campos separados e a mesma consulta ViaCEP do administrativo. Endereços antigos não são divididos automaticamente: a modal mostra o resumo anterior como referência e exige completar os campos para salvar no novo padrão. A compatibilidade da API com clientes antigos que enviam apenas texto continua disponível; alterações nesse texto removem detalhes estruturados divergentes.

## Sessão, empresa e permissões

- Cookie de sessão HttpOnly, Secure e SameSite Strict; sem tokens no localStorage.
- Token CSRF mantido em memória, renovado depois do login e enviado nas alterações.
- `/me` retorna somente as empresas com vínculo ativo. A troca carrega o contexto da empresa antes de montar sua tela e cancela consultas da tela anterior.
- Botões e rotas respeitam permissões e unidades, e a API revalida todas as solicitações.
- A API continua usando transações, filtros e RLS. Esconder um botão não substitui a autorização no servidor.
- Revogação passa a valer na próxima chamada ao servidor; atualização da página recupera os vínculos disponíveis. Não há notificação em tempo real de mudanças de acesso nesta etapa.

## Testes

Instalação do navegador de testes, na raiz:

```powershell
$env:PLAYWRIGHT_BROWSERS_PATH = Join-Path (Get-Location) 'work/playwright-browsers'
Push-Location src/web
npx playwright install chromium
Pop-Location
Remove-Item Env:\PLAYWRIGHT_BROWSERS_PATH
```

Após `npm run build`, com o PostgreSQL local iniciado:

```powershell
.\scripts\test-web.ps1
```

O host de testes aplica as migrations em um banco temporário, cria identidades de teste e inicia a API HTTPS em 7243 usando papel limitado. Executa Playwright e remove banco e papel ao terminar, sem apagar a base local `onentrega`. Assim como os testes do backend, admite `ONENTREGA_TEST_ADMIN_CS` para um PostgreSQL de desenvolvimento dedicado.

Os onze cenários cobrem login inválido, ausência de credenciais persistidas, cadastro de identidade e empresa, cadastro e edição concorrente de unidade, vínculo com perfil/unidade, troca de empresa e rota indevida, revogação na mesma sessão, menu móvel, erro de conexão com recuperação, logout e troca da própria senha. Incluem preenchimento e persistência do endereço, CEP inválido/inexistente, serviço indisponível, CEP geral, cadastro manual, respostas atrasadas, edição durante a busca e formulário responsivo. As respostas ViaCEP nos testes de navegador são controladas para evitar dependência externa; a integração também foi conferida com a resposta pública real de exemplo. As capturas de inspeção ficam em `work/qa` e os rastros de falha em `work/web-test-results`, ambos ignorados pelo Git.

Validação realizada em Chromium, nas larguras de 1440 e 390 pixels. Safari, Firefox e aparelhos físicos ainda precisam de validação antes da disponibilização comercial.


## Entradas e equipe da plataforma

`/adm` é a entrada exclusiva do proprietário e da equipe interna. Após o login, `/adm/empresas` lista as empresas contratantes e os usuários das distribuidoras. `/adm/equipe` lista e cadastra integrantes da plataforma. Nesta versão, todos esses integrantes possuem permissão administrativa completa, incluindo criar outros administradores; ainda não existe um perfil de suporte com permissões reduzidas.

`/entrar` é a entrada das distribuidoras. O formulário recusa contas do outro contexto e encerra a sessão recém-criada. Os portais compartilham a mesma identidade e o mesmo cookie neste domínio; não são sessões simultâneas independentes. As APIs administrativas exigem a política PlatformAdmin, independentemente da URL ou do menu. O caminho antigo `/plataforma` redireciona para `/adm/empresas`. Sair ou alterar a senha no painel administrativo retorna a `/adm`.

`GET/POST /api/v1/platform/team` gerenciam as identidades administrativas; `GET/POST /api/v1/platform/users` gerenciam as identidades das distribuidoras. O cadastro administrativo não promove uma conta existente por e-mail. Administradores não aparecem na seleção de responsável por uma empresa. O acesso operacional de suporte, específico e auditado, continua previsto para uma etapa futura.

Validação da separação administrativa: build Vue aprovado, 32 testes de integração e 13 testes de navegador aprovados, incluindo rejeição de contas no portal incorreto, cadastro e login de integrantes da plataforma e redirecionamento do caminho anterior.

Na equipe da plataforma, o botão **Editar** permite alterar e-mail (também usado no login) e situação ativo/inativo. A API `PUT /api/v1/platform/team/{id}` exige PlatformAdmin, rejeita contas de distribuidoras e e-mails duplicados. A própria conta não pode ser desativada. A desativação bloqueia também as requisições de uma sessão já aberta; a senha é mantida.

Validação da edição de integrantes: build Vue aprovado, 33 testes de integração e 14 testes de navegador aprovados.

Quando uma conta é desativada ou removida, a API encerra seu cookie e trata a requisição como anônima. As rotas protegidas continuam negadas, enquanto a página de entrada e a emissão de CSRF ficam disponíveis para autenticar outra conta ativa. Isso evita que uma sessão antiga bloqueie o próximo login.


## Identificação dos usuários por empresa

A aba **Usuários das empresas** exibe a coluna **Empresa · nome fantasia**, com todos os vínculos ativos de cada pessoa. Vínculos revogados deixam de aparecer; empresas inativas são identificadas. Quem não tem vínculos ativos aparece como **Sem empresa vinculada** e **Aguardando vínculo**.

O filtro de empresa e a busca por e-mail são combinados no servidor antes do limite de 100 resultados. É possível selecionar todas as empresas, uma empresa específica ou somente usuários sem vínculo. `GET /api/v1/platform/users` aceita `tenantId`, `search` e `unassigned=true`, e retorna `companies` com os metadados das empresas. A lista de responsáveis para novos cadastros não é reduzida pelos filtros desta aba.

A migration `PlatformMembershipDirectory` libera SELECT de vínculos para administradores ativos da plataforma, mantendo o acesso às unidades e demais tabelas operacionais restrito ao contexto de empresa. A consulta HTTP continua exigindo PlatformAdmin.

Validação desta melhoria: build Vue aprovado; quatro testes focados de integração aprovados (vínculos, filtros, revogação e RLS), além de um fluxo de navegador com filtros combinados e vistas de computador/celular. A suíte completa não foi executada nesta alteração. Para selecionar um fluxo no BrowserHost, use a variável opcional `ONENTREGA_E2E_GREP`.


## Usuários das empresas: nome e celular

Novos usuários das empresas são cadastrados com nome, celular com DDD e senha inicial. O celular é exibido como `(DD) 99999-9999` e armazenado somente com 11 dígitos; é único entre as identidades das empresas. A mesma pessoa e celular podem ter vínculos com várias empresas. O nome serve para identificação e o login em `/entrar` é feito por celular e senha. A equipe da plataforma mantém seu acesso por e-mail em `/adm`.

A listagem, a busca, a seleção de responsável, a equipe e os dados da sessão exibem nome e celular. A busca do diretório aceita nome ou celular (com ou sem máscara), combinados com o filtro de empresa. Vínculos são concedidos pelos responsáveis autorizados por meio do celular cadastrado; não existe autovínculo nem criação automática ao informar um número.

Cadastros antigos não recebem nomes ou números fictícios. Aparecem com o identificador anterior e **Completar cadastro**. O administrador usa **Editar** para preencher nome/celular. Essa conclusão substitui o identificador de login por celular e remove o e-mail anterior da identidade da empresa, preservando UUID, senha, histórico e vínculos. Até completar o cadastro, a pessoa não consegue usar o novo formulário de login por celular.

APIs: `POST /api/v1/platform/users` recebe `name`, `phoneNumber` e `password`; `PUT /api/v1/platform/users/{id}` recebe `name` e `phoneNumber`, exigindo PlatformAdmin. `POST /api/v1/auth/company-login?useCookies=true` autentica por `phoneNumber` e `password`, sob o limite compartilhado de cinco requisições de autenticação por minuto por IP e proteção CSRF. O modo `useCookies=false` emite token opaco do Identity para clientes compatíveis. `POST /api/v1/tenants/{id}/members/by-phone` exige permissão de gestão da equipe. O celular ainda não é verificado por SMS ou WhatsApp.

Validação desta evolução: 45 testes de integração e 17 testes de navegador aprovados, além do build Vue. A suíte cobre também conversão de cadastro antigo, senha preservada, duplicidade de celular, cookie/bearer, contas inativas, limite real de cinco requisições e isolamento de permissões.


## Caixa alta nos cadastros

Nome de usuário, razão social, nome fantasia, nome de unidade e campos textuais de endereço usam caixa alta. A interface converte o texto digitado/colado e o preenchimento do ViaCEP; a API normaliza antes da validação e da gravação, incluindo chamadas diretas. Acentos são preservados. E-mails, senhas, celular, CEP e identificadores técnicos mantêm seu tratamento específico. Senhas nunca são convertidas, mesmo quando exibidas pelo botão de visualização.

A regra vale para novos cadastros e alterações. Registros existentes não recebem atualização em massa; ao abrir um formulário de edição, os campos de texto são apresentados em caixa alta e passam a ser gravados assim quando salvos. Login, buscas, rótulos e textos de orientação da interface mantêm sua apresentação normal.

Validação da caixa alta: build Vue, 45 testes de integração e 17 testes de navegador aprovados, incluindo texto digitado em minúsculas, edição, ViaCEP e preservação do login/senha.


## Edição de empresas contratantes

Cada empresa possui um botão **Editar** que abre uma modal com razão social, nome fantasia e situação. A edição mantém o padrão de caixa alta e atualiza a listagem após salvar. Endereços e dados de unidades permanecem nas telas de unidades; a modal de empresa não troca responsáveis ou vínculos.

`GET /api/v1/platform/tenants/{id}` retorna os dados cadastrais e `version`. `PUT` no mesmo endereço recebe `name`, `legalName`, `isActive` e `expectedVersion`. Ambos exigem PlatformAdmin. A alteração é auditada como `tenant.updated`, não concede vínculo operacional ao administrador e não altera unidades ou membros. O controle de concorrência retorna 409 com `tenant_version_conflict` para versões antigas; a modal oferece carregar a versão atual antes de editar novamente.

Empresas inativas continuam no diretório administrativo e podem ser reativadas, mas suas operações e descoberta na sessão de usuários ficam indisponíveis enquanto inativas. A inativação não exclui históricos ou vínculos. A migration `TenantVersion` inicia empresas antigas na versão 1.

Validação da edição de empresas: build Vue, 50 testes de integração e 18 testes de navegador aprovados, incluindo carregamento com falha/recuperação, concorrência, edição em caixa alta, inativação/reativação e modal no celular.


## Endereço das unidades na central

As modais **Nova unidade** e **Editar unidade** usam o componente de endereço compartilhado com o cadastro administrativo: CEP, rua, número, bairro, cidade e UF. A consulta ViaCEP, a digitação manual e a caixa alta seguem o mesmo padrão. A edição carrega `addressDetails` e envia os campos separados, mantendo a versão exigida pela API. Recarregar uma versão concorrente também recarrega os campos do endereço.

Quando a unidade só tem endereço antigo em texto único, a modal o mostra como referência, sem presumir CEP, bairro ou cidade. O usuário preenche os campos completos ao salvar. Cabeçalho e botões ficam fixos na modal e os campos têm rolagem própria para permitir uso no celular.

Validação desta melhoria: build Vue e 19 testes de navegador aprovados, incluindo consulta ViaCEP, gravação e reabertura do endereço separado, conflito de edição, conversão manual do endereço antigo e botões visíveis na modal móvel. Não houve mudança no backend ou migration nesta etapa.

## Nome e edição dos funcionários da empresa

**Adicionar à equipe** solicita nome do funcionário, celular, senha inicial, perfil e unidades autorizadas. O administrador da empresa cria a conta e o vínculo pela própria central. Para contas existentes, a opção **Já possui acesso ao sistema** remove a senha do formulário e vincula o celular cadastrado. O nome em caixa alta é gravado no vínculo com a empresa (`TenantMembership.DisplayName`), sem alterar o nome usado por outra empresa. Cadastros antigos exibem o nome da identidade enquanto não possuem nome específico no vínculo.

Na lista, **Editar** abre a modal com nome, perfil e unidades atuais. O celular é somente leitura nessa edição, preservando a identidade compartilhada. A própria pessoa pode atualizar seu nome na empresa, mas seu perfil e suas unidades ficam protegidos para preservar o acesso. Vínculos revogados não podem ser editados ou reativados por essa operação.

`PUT /api/v1/tenants/{tenantId}/members/{membershipId}` recebe `name`, `roleId`, `allUnits`, `unitIds` e `expectedVersion`. Exige gestão da equipe e acesso a todas as unidades; perfis, unidades e vínculo são conferidos dentro da empresa. A alteração é auditada como `membership.updated`. A versão do vínculo aumenta também na revogação. Um conflito retorna 409 com `member_version_conflict`, e a modal oferece carregar a versão atual. A migration `MembershipProfileEditing` adiciona nome opcional e versão inicial 1, preservando os vínculos existentes.

Validação: build Vue e 53 testes de integração aprovados. Os 19 fluxos anteriores de navegador passaram; após corrigir a expectativa de status HTTP no teste novo, o fluxo de edição também passou em execução focada. Foram conferidos nome local, perfil/unidades persistidos, conflito com recarga, proteção do próprio acesso e modal em 1440 e 390 pixels. Migration aplicada na base local e frontend/API confirmados com HTTPS 200.

## Cadastro autônomo da equipe pela central

A plataforma cadastra a empresa e o administrador inicial. A gestão cotidiana de unidades, funcionários, perfis e unidades autorizadas pertence ao administrador da empresa. O formulário da equipe cria novos acessos com nome, celular e senha inicial; a opção **Já possui acesso ao sistema** mantém o vínculo explícito para contas existentes. O acesso é por celular/senha em `/entrar`, e cada pessoa pode alterar sua senha em **Minha conta**.

`POST /api/v1/tenants/{tenantId}/members/register` exige `members.manage` e escopo de todas as unidades. Recebe `name`, `phoneNumber`, `password`, `roleId`, `allUnits` e `unitIds`. Confere perfil/unidades da empresa e cria a identidade e o vínculo na mesma transação. Nunca promove uma conta a administrador da plataforma. Se o celular já existe, retorna 409 `member_phone_exists`, sem substituir dados, senha ou conceder vínculo automático; a interface orienta usar a opção de acesso existente. A senha segue as regras do Identity, sem conversão para caixa alta. Esta mudança não exige migration.

Validação: build Vue, 57 testes de integração e 20 fluxos de navegador aprovados. Incluem administrador criado pela empresa gerenciando unidades/equipe, login do funcionário recém-cadastrado, limites de permissão e filial, rejeição de cadastro inválido sem conta órfã, preservação de conta/senha existente e formulário móvel com botões acessíveis. Frontend e API atualizada respondem por HTTPS na execução local.

## Veículos por filial

O menu **Veículos** oferece cadastro, edição, busca por nome/placa e filtros por filial e situação. Os campos são nome/apelido, placa, tipo (moto, caminhonete ou outro) e filial ativa. A edição permite inativar e reativar, preservando UUID e histórico; não há exclusão. Nome e placa seguem a normalização para caixa alta. A placa é gravada sem separadores e exibida no formato antigo (`ABC-1234`) ou Mercosul (`ABC1D23`). A unicidade é por empresa, incluindo veículos inativos e outras filiais; empresas diferentes podem registrar a mesma placa sem acesso aos demais cadastros.

Administradores com `vehicles.manage` cadastram e editam somente nas filiais autorizadas. Atendentes recebem `vehicles.read`, com leitura das filiais autorizadas e sem botões de alteração. Entregadores não recebem acesso ao diretório da frota nesta etapa; a consulta do próprio veículo será parte do turno. As restrições são verificadas na API, mesmo quando o usuário conhece o identificador de outro veículo. A migration `FleetVehicles` inclui RLS, FK composta com a filial, formato/tipo validados no banco e permissões dos perfis existentes.

`GET/POST /api/v1/tenants/{tenantId}/vehicles` lista/cadastra; o GET aceita `unitId` opcional. `GET/PUT /api/v1/tenants/{tenantId}/vehicles/{id}` consulta/edita. O PUT recebe `name`, `plate`, `type`, `unitId`, `isActive` e `expectedVersion`. Tipos técnicos: `motorcycle`, `pickup`, `other`. A resposta inclui filial e versão. Conflitos retornam 409 com `vehicle_plate_exists` ou `vehicle_version_conflict`; a modal permite recarregar a versão atual. Criação/edição geram auditoria `vehicle.created`/`vehicle.updated`.

O cadastro ainda não fixa o entregador, define capacidade, acompanha localização ou abre jornada. O vínculo do responsável e o bloqueio de mudanças enquanto houver custódia pertencem ao futuro módulo de turnos/estoque. O piloto mantém a operação por filial e a regra já acordada de uma jornada ativa por entregador no sistema inteiro.

Validação: build Vue, 62 testes de integração e 21 fluxos de navegador aprovados. Incluem normalização/duplicidade de placa, edição com preservação do identificador, inativação/reativação, conflito e recarga, falha de consulta com recuperação, filtros, perfil de leitura, escopo de filial, CSRF, RLS e integridade por SQL direto. Capturas de computador e celular em `work/qa`. Migration aplicada no banco local, permissões dos administradores existentes conferidas e frontend/API com HTTPS 200.

## Clientes e endereços de entrega

O menu **Clientes** cadastra consumidores da distribuidora, sem criar uma conta de login. Os clientes pertencem à empresa e ficam disponíveis às suas filiais; não são compartilhados com outra empresa. Nome, observações e campos textuais de endereço usam caixa alta. O telefone aceita fixo ou celular com DDD e é salvo com dez ou onze dígitos. Telefones repetidos são permitidos; ao sair do campo, a interface consulta outros cadastros da mesma empresa e mostra um aviso, incluindo registros inativos. A consulta é orientativa e sua indisponibilidade não bloqueia o cadastro.

Cada cliente tem de um a dez endereços, com identificação (casa, trabalho etc.), CEP, rua, número, bairro, cidade, UF, complemento e ponto de referência. Um deles é principal. O componente ViaCEP é compartilhado com as unidades e possui identificadores acessíveis separados para cada endereço. A edição preserva os identificadores dos endereços mantidos; os removidos ficam inativos no banco, em vez de serem excluídos. O cliente também pode ser inativado e reativado sem trocar seu identificador.

O endereço pode ter localização confirmada no mapa com busca Geoapify e ajuste manual. O ponto só é persistido ao salvar o cliente e passa a ser copiado em novos pedidos sem nova consulta externa. Alterar os campos físicos do endereço invalida o ponto; pedidos anteriores conservam o snapshot. Salvar com localização pendente é permitido. Contratos, permissões e detalhes em [Mapa da Operação](mapa-operacao.md#localização-no-cadastro-do-cliente).

Administradores e atendentes recebem `customers.read` e `customers.manage`. Entregadores não recebem o diretório completo; os dados de uma entrega atribuída serão parte do módulo operacional. **Autorizar pagamento posterior** começa desmarcado e exige `customers.credit.manage` com acesso a todas as unidades. O atendente vê a autorização existente, mas não pode concedê-la ou revogá-la, inclusive por chamada direta à API. Uma edição cadastral sem esse campo preserva a autorização. Mudanças incrementam `creditPolicyVersion` e geram auditoria `customer.credit_policy.updated`; outras edições incrementam apenas a versão cadastral. A versão do cadastro protege todas as alterações contra sobrescrita concorrente.

`GET /api/v1/tenants/{tenantId}/customers` recebe `search`, `isActive`, `phoneNumber`, `excludeId`, `page` e `pageSize` e retorna `items`, `total`, `page` e `pageSize`. A busca e os filtros são executados antes da paginação, com limite de cem por página e vinte na central. `GET /customers/{id}` retorna o cadastro e endereços ativos; `POST /customers` cadastra; `PUT /customers/{id}` recebe também `isActive` e `expectedVersion`. Os corpos recebem `name`, `phoneNumber`, `notes`, `allowPayLater` e `addresses`; cada endereço traz `id` quando existente, `label`, `addressDetails`, `isPrimary`, `complement` e `reference`. IDs de endereços de outro cliente/empresa são recusados. Conflitos retornam 409 `customer_version_conflict`, com recarga explícita na modal. A migration `CustomerRegistry` adiciona RLS, FK composta e permissões aos perfis existentes.

O cadastro define a autorização de pagamento posterior. As dívidas efetivas são calculadas pelas entregas confirmadas, e os recebimentos posteriores ficam em **Pagamentos do Cliente**, conforme o [controle de pendências](pedidos.md#pendências-e-recebimentos-na-central--30112026). A listagem mostra os valores a receber e os recipientes a devolver da filial selecionada, com filtros próprios.

O extrato financeiro continua pendente. O [Extrato de Recipientes](recipientes.md) está implementado separadamente, com autorização própria, pendências manuais e devoluções recebidas na base vinculadas ao estoque de vazios. Não cria lançamentos financeiros.

Validação: build Vue, 68 testes de integração e suíte de 23 fluxos de navegador aprovados. Após ajustar a transição da paginação para esconder resultados antigos durante a nova consulta, os dois fluxos de clientes passaram novamente em execução focada. Cobertura inclui vários endereços/ViaCEP, principal, remoção lógica, recarga de edição concorrente, crédito restrito, cadastro por atendente, telefone compartilhado, inativação/reativação, pesquisa e paginação com mais de vinte registros, CSRF, RLS e FK composta. Capturas em computador/celular em `work/qa`; migration local e permissões dos administradores existentes conferidas, com frontend/API respondendo HTTPS 200.

## Catálogo único e modalidades de venda

O menu **Produtos** usa um único cadastro por produto: código, nome, situação e modalidades habilitadas, cada uma com preço independente. Cheio e vazio são condições físicas no futuro estoque, sem cadastros separados. Não há mais a aba de itens físicos nem a etapa de criar um produto comercial sobre outro cadastro. O catálogo pertence à empresa e é compartilhado pelas filiais; os futuros saldos continuarão separados por filial e condição.

| Modalidade | Entrega | Retorno esperado | Preço |
| --- | --- | --- | --- |
| Carga | Uma unidade cheia | Um recipiente vazio por unidade | Carga |
| Recipiente + carga | Uma unidade cheia | Nenhum recipiente | Total da venda, definido explicitamente |
| Somente recipiente | Um recipiente vazio | Nenhum recipiente | Recipiente vazio |

A empresa habilita apenas as modalidades que oferece. Um preço nulo desabilita a modalidade; zero não é preço válido. Os preços não são calculados uns a partir dos outros. Produto ativo exige pelo menos uma modalidade com preço positivo. É possível preparar um cadastro inativo sem preços e ativá-lo depois. Os preços usam decimal/numeric(12,2), de R$ 0,01 até R$ 9.999.999.999,99, com no máximo duas casas decimais. A tela aceita vírgula ou ponto e exibe BRL. Códigos/nomes usam caixa alta; códigos são únicos por empresa, incluindo inativos.

Administradores com catalog.manage e escopo de todas as unidades cadastram, editam, inativam e reativam. Atendentes recebem catalog.read para consulta; entregadores não recebem o diretório completo. A versão protege edições concorrentes, com recarga explícita na modal. Criação e edição são auditadas como product.created/product.updated.

GET/POST /api/v1/tenants/{tenantId}/products e GET/PUT /products/{id} recebem ou retornam code, name, exchangePrice, fullContainerPrice, emptyContainerPrice e isActive. PUT exige expectedVersion; respostas incluem id e version. Listagem aceita search, isActive, page e pageSize e filtra no servidor antes da paginação, com vinte por página na central e limite de cem na API. As rotas /stock-items foram removidas.

A migration UnifiedProductSales cria catalog_products com RLS, FK da empresa, unicidade de código e verificações de preços/modalidade ativa. Preserva as tabelas anteriores integralmente como legacy_products e legacy_stock_items, incluindo seus relacionamentos e RLS. Produtos comerciais anteriores preservam ID, nome, código, versão e preço: com vazio esperado, o preço vira Carga; sem retorno esperado, vira recipiente + carga. Itens cheios/outros ainda sem produto comercial são reaproveitados com o mesmo ID e sem preço, inativos para configuração. Cadastros vazios isolados e conflitos de código permanecem preservados no arquivo legado, sem pareamento por nomes ou fusão automática. O filtro inicial mostra todos os produtos. Não há exclusão dos dados antigos. A reversão automática desta migration é bloqueada para não descartar modalidades novas; exige backup ou migration de reconciliação.

Pedidos, aplicativo do entregador, saldos e conferência da jornada ainda são próximos módulos. A decisão funcional está registrada em especificacao-v1.md: modalidade por item, quantidade, instrução de entrega/retorno e preço congelados no pedido, além de conferência que distingue venda de recipiente de diferença na carga.

Validação: build Vue, 75 testes de integração e 25 fluxos de navegador aprovados. Inclui migração com preservação de IDs, preços e tabelas originais, modalidades independentes, bloqueio de preço inválido, ativação com modalidade, edição concorrente, permissão de consulta e isolamento por empresa. Capturas desktop/mobile em work/qa. Migration aplicada na base local; os dois itens anteriores foram reaproveitados sem preços e inativos para configuração, com RLS forçado e privilégios limitados conferidos. Frontend/API em HTTPS 200.

## Padrão de valores monetários

Todos os campos monetários da central devem usar o componente MoneyInput.vue. Ele preserva a digitação em reais e, ao sair do campo, apresenta ponto de milhar, vírgula decimal e duas casas: 120 vira 120,00; 1200,5 vira 1.200,50. Abertura e recarga de edição seguem a mesma apresentação. A moeda é indicada no rótulo; listagens e resumos usam formatPrice em BRL. Os três campos de modalidade do catálogo já usam o componente compartilhado; não há outros campos de edição monetária implementados neste momento.

Os helpers de price.ts convertem a apresentação para número antes do envio à API, sem alterar o valor por causa dos separadores. Preços de venda continuam exigindo valor positivo; a formatação compartilhada não define as regras de cada operação. Entradas com mais de duas casas decimais ou agrupamento inválido não são arredondadas ou convertidas em zero. O padrão para os campos futuros está registrado em AGENTS.md.

Validação do padrão monetário: build Vue aprovado, dois fluxos de catálogo no navegador aprovados com o componente compartilhado e quinze verificações de conversão/formatação aprovadas. Conferida a gravação de 1.235,25 como 1235.25 na API, além de 120 para 120,00 e formatação das três modalidades. Não houve mudança de backend ou migration nesta revisão.

## Estoque na base de cada filial

O menu Estoque apresenta Saldos e Histórico para uma filial por vez. Cada produto do catálogo possui quantidades distintas de cheios e vazios nessa base. Produtos ainda sem movimentação aparecem com zero e versão zero, sem criar registros no banco apenas por consulta. Nenhum saldo inicial é inferido. Produtos inativos aparecem identificados e podem ser conferidos, pois os recipientes físicos podem continuar na base. Filiais inativas admitem consulta do histórico e bloqueiam novas movimentações.

Administradores com inventory.manage registram apenas nas filiais autorizadas para seu vínculo, incluindo administradores com escopo limitado a uma filial. Atendentes recebem inventory.read para consulta dos saldos/histórico de suas filiais. Entregadores não recebem o diretório de estoque. A escolha de uma filial na interface não concede autorização; a API verifica o escopo e as referências dentro da empresa em todas as rotas.

A ação Movimentar de cada produto abre a modal com filial, produto e saldo consultado:

- Entrada: adiciona cheios e/ou vazios à base.
- Saída: retira cheios e/ou vazios da base, sem permitir saldo negativo.
- Contagem / ajuste: recebe as quantidades físicas contadas, substitui os saldos e registra a diferença. Pode ser usada na contagem inicial e em correções, sem apagar a movimentação original.

Todas as operações exigem quantidades inteiras não negativas e motivo de três a quinhentos caracteres, normalizado para caixa alta. Entradas/saídas exigem ao menos uma unidade; uma contagem pode confirmar zero. Não são definidos fornecedores, compras, custos, perdas/danos ou regras comerciais de recebimento nesta etapa: estes são registros manuais de estoque sob responsabilidade do administrador. O horário do servidor, o vínculo responsável, os deltas e os saldos após cada registro ficam no histórico. Não há edição nem exclusão do histórico; um trigger também rejeita UPDATE/DELETE dos movimentos por SQL.

GET /api/v1/tenants/{tenantId}/inventory/balances exige unitId e aceita search/page/pageSize. Retorna products com productId, code, name, productIsActive, fullQuantity, emptyQuantity e version dentro de items/total/page/pageSize. GET /inventory/balances/{productId}?unitId=... retorna um saldo. GET /inventory/movements exige unitId e aceita productId/page/pageSize; retorna histórico paginado, com produto, tipo, deltas, saldos resultantes, motivo, responsável e horário. A central usa vinte registros por página; a API limita a cem. Buscas e paginação são aplicadas no servidor.

POST /inventory/movements recebe operationId (UUID), unitId, productId, kind (entry/exit/count), fullQuantity, emptyQuantity, reason e expectedVersion. A gravação de saldo, documento e auditoria é atômica. O servidor bloqueia a linha da filial na transação, inclusive quando o produto ainda não tem saldo, serializando as alterações da mesma base. A versão consultada deve coincidir; uma alteração concorrente retorna 409 stock_version_conflict e a modal exige carregar o saldo atual antes de enviar novamente. O limite de armazenamento é int32 por condição, sem relação com capacidade física de veículos.

A identificação da operação evita repetição após perda de resposta: o mesmo UUID com o mesmo pedido normalizado retorna o registro já confirmado, antes de conferir a versão antiga, sem aplicar deltas outra vez. A reutilização do identificador com dados diferentes retorna 409 stock_operation_conflict. O formulário preserva o identificador em falhas de conexão; carregar um saldo atual inicia uma nova operação explicitamente. Campos alterados após uma resposta perdida não são aplicados silenciosamente ao mesmo identificador. O horário é normalizado à precisão de microssegundos do PostgreSQL para coincidir entre resposta inicial e repetição.

A migration UnitStock adiciona unit_stock_balances e unit_stock_movements, RLS forçado, FKs compostas para filial/produto/vínculo, verificações de saldos/direção e imutabilidade do histórico. Inclui permissões nos perfis existentes; novas empresas recebem as mesmas permissões. Auditoria usa stock.entry, stock.exit e stock.count. Os dados anteriores do catálogo e os cadastros existentes são preservados.

Este módulo controla o estoque físico na base. Carregamentos, reposições e devoluções de veículos são registrados em **Turnos Operacionais → Carga**, que atualiza a base e o turno atomicamente e impede encerrar com saldo em posse. Uma saída manual de estoque não cria carga nem entrega. A opção **Reposição entre Veículos** movimenta cheios entre turnos da mesma filial e devolve os vazios ao veículo de origem, com histórico nas duas cargas. Consulte `pedidos.md` para o fluxo de entregas parciais, continuação automática e reposição na rua.

Validação do estoque: build Vue, 82 testes de integração e suíte completa de 27 fluxos de navegador aprovados. Após limpar os avisos antigos na troca de operação, os dois fluxos de estoque passaram novamente. Cobertura inclui cheios/vazios, contagem inicial/corretiva, histórico imutável, leitura do atendente, filial isolada, CSRF, RLS/FKs, saldo negativo, limite de armazenamento, versões concorrentes, chamadas simultâneas em conexões distintas e resposta perdida sem duplicar efeitos. Capturas de computador e celular em work/qa. Migration aplicada na base local; RLS, trigger do histórico e permissões dos perfis existentes conferidos. Frontend/API HTTPS 200. Nenhuma quantidade real foi criada pelos testes.

## Mapa da Operação

O menu **Mapa da Operação** reúne destinos de pedidos ativos e últimas posições dos entregadores por filial. As posições chegam por SignalR, com reconexão e contingência por consulta HTTP a cada 10 segundos. Consulte o fluxo de confirmação, permissões e configuração em [Mapa da Operação](mapa-operacao.md).
