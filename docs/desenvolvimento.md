# OnEntrega — Execução e estado da implementação

## Implementação atual

Estado consolidado em 09/12/2026: [funcionalidades, decisões, evidências e pendências para retomar o projeto](estado-projeto-2026-12-09.md). As seções datadas ao longo deste documento preservam a evolução e os resultados das respectivas execuções.

Avisos da operação: atribuição, retirada e mudança de itinerário agora chegam ao app pelo SignalR existente e são exibidos pelo Android como notificações locais. O sino permite solicitar a permissão, ativar/desativar e ajustar o canal de som. Não utiliza Firebase e depende do processo e da conexão ativos. O backend publica após commit, apenas ao destinatário reautorizado; reenvios e alterações de sequência pelo próprio entregador não repetem avisos. O app valida o contexto e consulta os dados atuais ao tocar. Reconexão recupera a operação, sem histórico/replay de notificações perdidas. [Funcionamento e testes](../src/mobile/README.md#avisos-da-operação--09122026).

Produtos comuns: o catálogo distingue **Com Recipiente** e **Produto Comum**, este com preço próprio e **Venda por Unidade**. Estoque, carga, transferência, atribuição e entrega parcial suportam pedidos mistos. As telas e o cache do app preservam a distinção; produtos comuns não recolhem nem geram pendência de recipiente. O tipo é imutável após o cadastro para preservar o histórico. [Uso e regras](pedidos.md#produtos-comuns--venda-por-unidade).

- Solução .NET 10 LTS com Api, Application, Domain, Infrastructure e Contracts.
- Entity Framework Core e Npgsql, com migrations `InitialAccess`, `TenantRowSecurity`, `TenantDiscovery`, `StructuredUnitAddress` e `TenantLegalName`.
- Identidades globais usando ASP.NET Core Identity. A plataforma provisiona o responsável inicial; administradores da empresa cadastram sua equipe por uma rota autenticada e limitada à própria empresa. O registro genérico do Identity permanece restrito à plataforma.
- Cadastro de empresa com primeira unidade, responsável e perfis iniciais.
- Consulta, criação e edição de unidades, incluindo versão para detectar edição concorrente.
- Cadastro e edição de veículos por filial, com placa normalizada única na empresa, situação ativo/inativo e versão otimista. Migration `FleetVehicles` com RLS e permissões para papéis existentes.
- Cadastro de clientes por empresa, endereços de entrega com principal/complemento/referência, telefone compartilhado com aviso e pesquisa paginada. Migration `CustomerRegistry` com RLS e FK composta de endereço/cliente.
- Endereço estruturado opcional em unidades, com CEP, rua, número, bairro, cidade e UF; o cadastro da primeira unidade usa esses campos e consulta ViaCEP.
- Vínculos de usuários com empresa, perfil e unidades autorizadas; revogação de vínculo.
- Perfis Administrador, Atendente e Entregador, com permissões para os módulos implementados e escopo por filial. Administradores gerenciam veículos nas unidades autorizadas; atendentes têm somente leitura dos veículos. Administradores e atendentes cadastram clientes; pagamento posterior exige permissão específica e escopo de todas as unidades. Os guias dos módulos detalham as permissões operacionais.
- Filtros de consulta, validação de escrita, FKs compostas e RLS no PostgreSQL.
- Auditoria mínima das alterações operacionais implementadas.
- Testes de integração usando PostgreSQL real, banco temporário e papel de acesso limitado.
- Central Vue 3 com TypeScript e Vite: login, empresas disponíveis, visão geral, unidades, equipe e administração da plataforma.
- Testes no Chromium contra a API e PostgreSQL reais, com dados temporários e telas responsivas.

Os documentos de especificação e arquitetura também descrevem objetivos futuros; conferir o registro consolidado e os guias de cada módulo para distinguir implementação de planejamento. Estoque, catálogo, recipientes, pedidos, distribuição por viagens, carga e conferência estão implementados. A [interface Flutter](../src/mobile/README.md) possui turno, viagens, confirmação parcial, persistência/sincronização móvel, GPS e mapa com rota. Cobrança de assinaturas e agente de WhatsApp continuam fora desse recorte. O funcionamento da central está em [Central web](central-web.md).

## Requisitos e versões

SDK fixado em `global.json`: 10.0.405, com atualização de patch permitida. Runtime e dependências diretas Microsoft/EF Core: 10.0.16; provedor PostgreSQL: 10.0.3. A versão do provedor não precisa ter o mesmo patch do EF, mas precisa ser compatível com sua versão principal.

O SDK local preparado para este ambiente está em `.tools/dotnet`, ignorado pelo Git. Em outra máquina, instalar o SDK compatível com `global.json`. O wrapper `scripts/dotnet.ps1` usa a instalação local quando existe, ou o `dotnet` do PATH, mantendo cache NuGet e arquivos do CLI em `work/`.

Docker Compose usa PostgreSQL 18. O volume nomeado guarda os dados entre reinícios; a imagem acompanha patches da versão principal. Antes do deploy, definir imagem/digest e rotina de atualização do ambiente de produção.

## Ambiente local

Na raiz do projeto, em PowerShell:

```powershell
.\scripts\initialize-local.ps1
.\scripts\migrate-local.ps1
```

O primeiro comando gera `.env` se ele não existir, com senhas aleatórias diferentes, e inicia apenas o PostgreSQL do projeto. O serviço publica a porta 54329 somente em localhost.

Papéis:

| Papel | Uso |
| --- | --- |
| `onentrega_migrator` | Inicialização e migrations do ambiente local; credencial privilegiada |
| `onentrega_app` | Execução da API; sem propriedade das tabelas, superusuário ou desvio de RLS |

`infra/postgres/init-app-role.sh` configura a credencial limitada e os privilégios padrão para tabelas criadas pelo migrador. É executado apenas na inicialização de um volume novo. Alterar senhas em `.env` não altera automaticamente um banco já inicializado.

As migrations não rodam automaticamente ao iniciar a API. Usar `migrate-local.ps1` para aplicá-las. O comando de verificação do modelo é:

```powershell
.\scripts\dotnet.ps1 ef migrations has-pending-model-changes `
  --project src/backend/OnEntrega.Infrastructure `
  --startup-project src/backend/OnEntrega.Api
```

## Primeiro administrador

O administrador da plataforma é o acesso master do proprietário do SaaS. A API cria esse acesso automaticamente ao iniciar quando a configuração `Bootstrap:Email` está presente, usando ASP.NET Core Identity e seu armazenamento EF Core. As migrations devem ser aplicadas antes; não há senha fixa nem credencial em `HasData`, migrations ou snapshots.

No ambiente Windows local, depois das migrations, configurar uma vez:

```powershell
.\scripts\configure-platform-admin.ps1 -Email 'administrador@seu-dominio.com' -GeneratePassword
.\scripts\run-backend.ps1
```

Para escolher a própria senha, omitir `-GeneratePassword`: o terminal pede a senha sem exibi-la. A configuração é guardada em `work/platform-admin.credential.xml`, ignorada pelo Git, com a senha protegida por DPAPI para o usuário Windows atual. O script `run-backend.ps1` carrega essa configuração apenas quando não há variáveis de bootstrap definidas no processo. A senha não é enviada como argumento de linha de comando.

Para consultar a senha inicial gerada, executar no seu terminal local:

```powershell
.\scripts\configure-platform-admin.ps1 -Show
```

Esse comando exibe a credencial no terminal; não incluí-lo em logs compartilhados. O arquivo protegido é específico do usuário/máquina Windows. Em produção, fornecer `Bootstrap__Email` e `Bootstrap__Password` pelo gerenciador de segredos do ambiente. As variáveis também podem ser usadas no desenvolvimento:

```powershell
$env:Bootstrap__Email = Read-Host 'E-mail do administrador da plataforma'
$taskSecret = Read-Host 'Senha inicial (mínimo 12 caracteres)' -AsSecureString
$env:Bootstrap__Password = [System.Net.NetworkCredential]::new('', $taskSecret).Password
try {
    .\scripts\run-backend.ps1
} finally {
    Remove-Item Env:\Bootstrap__Email, Env:\Bootstrap__Password -ErrorAction SilentlyContinue
    $taskSecret = $null
}
```

O bootstrap cria a identidade uma única vez e não altera a senha ou o identificador nas inicializações seguintes. Se o e-mail existir como usuário comum ou administrador inativo, a inicialização falha sem promover nem reativar a conta. Uma trava transacional PostgreSQL evita criações duplicadas em inicializações simultâneas. Sem configuração, nenhuma conta padrão é criada.

Depois do primeiro provisionamento, as variáveis ou o arquivo local podem ser removidos: a conta permanece no banco. Alterar a senha na configuração não redefine a senha existente. O parâmetro `--bootstrap-admin` continua disponível para provisionar/verificar o acesso e encerrar sem iniciar o servidor HTTP.

## Subir a API

```powershell
.\scripts\run-backend.ps1
```

- Endereço local: `https://localhost:7241`.
- Verificação de processo: `GET /health/live`.
- Contrato OpenAPI: `GET /openapi/v1.json` no ambiente Development.
- O script gera um certificado autoassinado e senha aleatória em `work/https`, válido por 90 dias. Para acesso pelo navegador, executar `.\scripts\trust-local-https.ps1` com PowerShell 7.5 ou superior: esse comando separado registra o certificado público de localhost no armazenamento de confiança do usuário Windows atual. Recarregar a aba após o registro. Não desabilitar validação TLS no aplicativo de produção. Para renovar o certificado local, substituir os dois arquivos gerados após encerrar a API e o Vite, gerar novamente e executar o comando de confiança para o novo certificado.

O script carrega a credencial limitada e usa Development somente no processo local. A API recusa inicialização com papel superusuário, `BYPASSRLS` ou proprietário da tabela de unidades.

## Autenticação e proteção das chamadas

Os endpoints do Identity estão em `/api/v1/auth`. Não há emissão de JWT próprio: a opção bearer usa tokens opacos protegidos pelo ASP.NET Core Identity, com renovação em `/refresh`.

Fluxo para navegador:

1. Buscar `GET /api/v1/auth/csrf`, guardar o cookie e usar o campo `token` como cabeçalho `X-CSRF-TOKEN`.
2. Fazer `POST /api/v1/auth/login?useCookies=true` com `email` e `password`.
3. Buscar novo token CSRF após o login, agora vinculado à identidade autenticada.
4. Enviar cookies e cabeçalho CSRF nas alterações. A sessão usa cookie HttpOnly, Secure e SameSite Strict.

Para chamadas bearer, o login sem `useCookies=true` retorna `accessToken` e `refreshToken`. O login inicial também recebe proteção CSRF; primeiro buscar `/csrf` e manter seu cookie. Depois, chamadas com bearer válido não exigem CSRF. Apenas acrescentar um cabeçalho bearer inválido não dispensa essa proteção.

O aplicativo Flutter já guarda os tokens no armazenamento seguro quando **Lembrar meu acesso** está marcado, renova a sessão pela API e revalida os vínculos ao reabrir. A senha não é persistida; a [documentação móvel](../src/mobile/README.md#autenticação-e-https) detalha o fluxo. Logout remove a sessão em cookie; no app, também remove os tokens locais. Revogar vínculo ou desativar conta bloqueia novas chamadas operacionais, pois o servidor revalida usuário e vínculo em cada requisição.

O envio de e-mail para confirmação/recuperação ainda não foi integrado. Não oferecer esse fluxo ao usuário final até configurar e testar o serviço de envio. A administração inicial de identidades é manual.

A alteração da própria senha está disponível na central em **Alterar senha**, usando `POST /api/v1/auth/manage/info` com `oldPassword` e `newPassword`. O Identity verifica a senha atual e a política da nova senha. A interface exige confirmação, encerra a sessão após sucesso e encaminha para novo login. A redefinição administrativa pontual de uma conta local não altera a política global de senhas do produto.

As chaves de proteção ficam em `.data-protection` no conteúdo da API, ou no caminho `DataProtection__KeyPath`. Em Windows, são protegidas com DPAPI. Produção exige diretório persistente, proteção de chaves adequada ao ambiente e compartilhamento correto quando houver várias instâncias. Não guardar chaves, senhas ou tokens no Git.

## Provisionamento de empresa e equipe

Essas ações estão disponíveis nas telas da central. A administração da plataforma cadastra acessos e empresas; o responsável da empresa administra suas unidades e sua equipe.

Endpoints de sessão e consulta administrativa:

- `GET /api/v1/me`: identidade e empresas com vínculo ativo do usuário autenticado.
- `GET /api/v1/platform/tenants`: diretório de nomes e situação das empresas, restrito à plataforma.
- `GET /api/v1/platform/users?search=...`: até 100 identidades ativas das distribuidoras (exclui administradores da plataforma), restrito à plataforma.

A migration `TenantDiscovery` permite listar os nomes das próprias empresas e o diretório administrativo sem liberar as tabelas operacionais. O contexto de usuário permanece restrito à transação.

Como administrador da plataforma autenticado:

1. `POST /api/v1/platform/users` com `name`, `phoneNumber` e `password` cria a identidade e retorna seu `id`.
2. `POST /api/v1/platform/tenants` recebe `name` (nome fantasia), `legalName` (razão social), `ownerUserId`, `unitName` e `unitAddress`, além dos detalhes estruturados do endereço.
3. A empresa recebe uma primeira unidade, responsável com todas as unidades e os três perfis iniciais.

Como responsável pela empresa:

- `GET /api/v1/tenants/{tenantId}/context`: vínculo e permissões efetivas.
- `GET/POST /api/v1/tenants/{tenantId}/units`: consultar/criar unidades.
- `GET/PUT /api/v1/tenants/{tenantId}/units/{unitId}`: consultar/editar; edição exige `expectedVersion`.
- `GET /api/v1/tenants/{tenantId}/roles`: perfis e permissões para atribuição.
- `GET/POST /api/v1/tenants/{tenantId}/members`: listar/adicionar vínculos.
- `POST /api/v1/tenants/{tenantId}/members/register`: cadastrar nome, celular, senha inicial, perfil e unidades de um funcionário pela central. Exige gestão da equipe em todas as unidades; cria identidade e vínculo na mesma transação. Celular existente retorna 409 `member_phone_exists`, sem alterar credenciais ou vincular automaticamente.
- `POST /api/v1/tenants/{tenantId}/members/by-phone`: vincular identidade existente pelo celular, perfil e unidades. A listagem retorna nome, celular, perfis e unidades. A rota antiga por e-mail permanece para compatibilidade de identidades antigas; os formulários usam celular.
- `DELETE /api/v1/tenants/{tenantId}/members/{membershipId}`: revogar vínculo, preservando histórico. Não permite autorrevogação nesta etapa.

Exemplo de inclusão de vínculo:

```json
{
  "userId": "identificador-da-identidade-criada-pela-plataforma",
  "roleId": "identificador-de-um-perfil-desta-empresa",
  "allUnits": false,
  "unitIds": ["identificador-da-unidade-autorizada"]
}
```

Os valores ilustrativos devem ser substituídos por UUIDs retornados pela API. A plataforma cria a empresa e seu responsável inicial. Depois, o administrador da empresa usa a central para criar unidades, cadastrar funcionários com celular/senha e definir perfis e unidades autorizadas, sem intervenção da plataforma. A opção de vincular conta existente preserva a senha e os outros vínculos. Convites, definição de senha pelo destinatário e edição customizada de perfis ficam para uma etapa seguinte.

Um administrador da plataforma não ganha acesso automático à operação de uma empresa. O tenant na rota é uma solicitação de contexto: o servidor verifica o vínculo antes de usá-lo. Sem vínculo, retorna 404, sem confirmar dados de outra empresa.

Novos cadastros exigem `legalName` com 2 a 200 caracteres após remover espaços externos. `name` continua sendo o nome fantasia, com limite de 160 caracteres. A API de criação, o diretório da plataforma e `/me` retornam os dois campos; nomes fantasia continuam sendo usados nos menus. A coluna `legal_name` é anulável para preservar os registros antigos, sem copiar o nome fantasia como se fosse sua razão social.

No cadastro da empresa, `unitAddressDetails` recebe `postalCode` (oito dígitos), `street`, `number` (aceita `s/n`), `neighborhood`, `city` e `state` (UF brasileira). A API valida o objeto aninhado, salva os campos individualmente e compõe o resumo. Criação/edição de unidades também admite `addressDetails`; consultas devolvem esse objeto quando disponível. Os campos novos da migration são anuláveis para preservar endereços anteriores sem inferir divisões incorretas. Atualização legada que muda apenas o nome mantém os detalhes; alteração do texto de endereço sem detalhes estruturados os remove.

## Testes

```powershell
.\scripts\test-backend.ps1
```

O script usa a credencial privilegiada local apenas para criar um banco e papel temporários. Migrations e preparação usam essa credencial; as chamadas da API e os testes de isolamento usam um papel sem privilégios de desvio de RLS. O banco e o papel gerados pelos testes são removidos ao final. A base `onentrega` não é apagada.

Se necessário, fornecer `ONENTREGA_TEST_ADMIN_CS` apontando para um PostgreSQL de desenvolvimento dedicado com permissão de criar banco e papel. O script não deve apontar para produção.

Cobertura atual: autenticação obrigatória, distinção de administrador da plataforma, descoberta das próprias empresas, vínculo por celular, isolamento entre empresas, escopo de unidade, perfis, revogação, edição com versão antiga, CSRF com cookie, SQL direto sob RLS, FKs compostas e ausência de vazamento ao reutilizar conexão. Inclui provisionamento automático e proteção das contas existentes, persistência/validação do endereço estruturado e razão social independente do nome fantasia, com rejeição de dados ausentes ou inválidos. Resultado validado: 50 testes aprovados, sem ignorados. Inclui cadastro e autorização da equipe da plataforma, separação das identidades e rejeição do vínculo de um administrador como responsável de distribuidora.

Os testes de navegador estão descritos no guia da central e são executados com `.\scripts\test-web.ps1` após o build do Vue e a instalação do Chromium.

## Próximas etapas

As integrações de pedidos/turnos/carga, reservas, reposições entre veículos, entrega/recebimento e sincronização já foram concluídas. As pendências atuais de validação estão no [registro de 09/12/2026](estado-projeto-2026-12-09.md#pendências-para-a-próxima-validação): aparelho físico, hospedagem, histórico maior, teste prolongado e investigação dos picos de latência. Convite seguro e recuperação de conta por celular permanecem como evolução funcional; a próxima funcionalidade ainda deve ser definida.

As decisões funcionais ainda em aberto estão na especificação. A estrutura inicial não autoriza presumir regras de crédito, capacidade de veículos ou cobrança recorrente que não foram definidas.


Portais separados: `/adm` (proprietário e equipe interna), `/adm/empresas` (empresas contratantes), `/adm/equipe` (administradores internos) e `/entrar` (distribuidoras). Consulte `central-web.md` para as permissões e os limites da sessão compartilhada. `GET/POST /api/v1/platform/team` requerem PlatformAdmin. Contas administrativas não podem ser responsáveis ou integrantes de uma distribuidora nos novos vínculos.


Usuários das empresas agora usam nome e celular único de 11 dígitos; o login da central é por celular e senha. A equipe da plataforma continua com e-mail. Consulte `central-web.md`, seção “Usuários das empresas: nome e celular”, para os contratos atualizados e a conclusão de cadastros antigos. A migration `CompanyUserPhone` adiciona o nome e o índice único de celular.

Edição das empresas: `GET/PUT /api/v1/platform/tenants/{id}` exigem PlatformAdmin. O PUT recebe `name`, `legalName`, `isActive` e `expectedVersion`; a migration `TenantVersion` inicializa os cadastros existentes em 1 e habilita controle de concorrência. Alterações são auditadas. A modal e a política de suspensão estão descritas em `central-web.md`.

Catálogo implementado em cadastro único: a migration UnifiedProductSales cria catalog_products com RLS, preços independentes de Carga, Recipiente + Carga e Somente Recipiente, preservando os registros anteriores em tabelas de arquivo. Administradores com acesso a todas as unidades gerenciam preços; atendentes consultam. Preços nulos desabilitam modalidades. Os contratos e a migração dos cadastros estão detalhados em central-web.md; regras operacionais futuras em especificacao-v1.md. O estoque de base foi acrescentado pela migration UnitStock; pedidos e conferência de jornada permanecem para as próximas etapas.

Validação desta revisão: build Vue, 75 testes de integração e 25 fluxos de navegador aprovados. Migration local aplicada com RLS conferido e serviços HTTPS em execução.

Estoque de base implementado: migration UnitStock, GET de saldos/histórico e POST de movimentação com motivo, versão e identificador de operação. Leia central-web.md para contratos, permissões, concorrência e repetição segura. Validação atual: build Vue, 82 testes de integração e 27 fluxos de navegador aprovados; dois fluxos de estoque revalidados após ajuste de aviso na modal. Migration local aplicada e serviços HTTPS em execução.

## Carga por Turno — 27/11/2026

A migration `20261127223230_ShiftCargo` acrescenta saldos e histórico de carga, com colunas tipadas, FKs compostas por empresa/filial/produto, índices por turno e data e RLS forçado. O histórico não possui políticas de alteração/exclusão e também tem trigger de imutabilidade. Não há JSON operacional novo.

- `GET /api/v1/tenants/{tenantId}/shifts/{shiftId}/cargo?page=1`: saldos por produto e histórico paginado (20 registros). A central exige `shifts.read` e acesso à filial; entregadores com `shifts.operate` consultam somente o próprio turno em uma filial autorizada. O retorno não expõe o estoque da base.
- `POST` no mesmo caminho: exige `inventory.manage` e acesso à filial. Recebe `operationId`, `productId`, `kind` (`load` ou `return`), quantidades inteiras `fullQuantity`/`emptyQuantity`, `reason`, `expectedCargoVersion` e `expectedStockVersion`.
- `load` retira da base e acrescenta à carga; `return` faz o inverso, sempre na filial do turno. Reposições usam a mesma operação `load`. Ao menos uma quantidade deve ser positiva. Saldos negativos e valores acima de `int.MaxValue` são rejeitados antes de qualquer gravação.
- A transação da requisição bloqueia primeiro a filial, depois o turno. O mesmo bloqueio da filial já protege entradas, saídas, contagens e recebimentos de recipientes. Estoque, carga, histórico e auditoria são gravados atomicamente. Reenvio do mesmo ID e conteúdo não duplica efeitos; reutilização com conteúdo diferente retorna conflito. A versão do turno muda a cada transferência.
- Turnos abertos aceitam carregamento/devolução. Em conferência, somente devolução; encerrados, somente leitura/reenvio exato. Produtos e filiais inativos ainda aceitam devolução de carga existente, mas não novos carregamentos.
- Solicitação e confirmação de fechamento bloqueiam a linha do turno. Confirmação rejeita qualquer saldo cheio/vazio ainda em posse, além de verificar a versão. Devolver os itens não encerra o turno automaticamente.

Na central, abrir **Turnos Operacionais → Carga → Movimentar Carga**. Administradores registram transferências; atendentes autorizados consultam. A modal mostra os saldos na base e em posse, possui busca/paginação de produtos e histórico com horário, responsável, motivo e quantidades antes/depois. No Flutter, **Minha Carga → Atualizar Carga** consulta o saldo real do próprio turno. Carga física exige conexão nesta etapa; não simula sincronização offline, entregas, transformação de cheios em vazios nem transferências entre entregadores. Esses fluxos deverão produzir suas próprias movimentações quando implementados.

Antes da atualização local, foi salvo `work/checkpoints/2026-11-27-carga/before-migration.dump` (ignorado pelo Git).

Validação: os 120 testes existentes de backend passaram; os cinco novos testes de carga passaram na execução específica após corrigir uma asserção sobre o bloqueio de edição via RLS. Os 30 demais fluxos de navegador e o fluxo ampliado de turnos/carga passaram, incluindo reenvio após resposta 503 com gravação já efetivada, devolução, bloqueio de encerramento, proteção da modal e telas desktop/móvel. Flutter com 14 testes aprovados, análise sem avisos e APK debug compilado/aberto no emulador. Modelo EF sem alterações pendentes; novas tabelas com RLS forçado e nenhum índice inválido no banco local. Bancos e papéis temporários removidos ao final.

## Atribuição de Pedidos — 27/11/2026

Migration `20261127233831_OrderAssignments`. A central atribui manualmente pedidos Aguardando a turnos abertos na mesma filial, com vínculo/perfil de operação ativo e veículo disponível. Preços, endereço e condições acordadas permanecem preservados. O pedido passa a **Atribuído**, com dados do turno, entregador, veículo, responsável e horário em colunas próprias. O índice parcial `ix_orders_assigned_shift` atende à fila por turno e horário de atribuição; FKs compostas garantem empresa e filial iguais. As tabelas existentes mantêm RLS forçado.

A reserva é calculada a partir dos itens dos pedidos atualmente atribuídos: Carga e Recipiente + Carga reservam cheios; Somente Recipiente reserva vazios. As quantidades físicas permanecem em posse do entregador; a atribuição não efetua saída adicional da base, entrega, recebimento ou coleta de vazios. A consulta de carga separa em posse, reservado e livre. Devolver itens reservados à base é bloqueado.

Contratos sob `/api/v1/tenants/{tenantId}`:

- `GET /orders/{id}/assignment-options`: com `orders.manage`, retorna turnos abertos da filial, necessidade do pedido e carga livre, indicando os que conseguem atendê-lo.
- `POST /orders/{id}/assign`: `operationId`, `shiftId`, `expectedVersion`; exige `orders.manage`, turno aberto e autorização atual do entregador. A evolução de 28/11/2026, descrita abaixo, acrescenta quantidades por viagem e aceita carga insuficiente com pendência.
- `POST /orders/{id}/unassign`: `operationId`, `expectedVersion`, `reason` (3–500 caracteres); exige `orders.manage`, devolve o pedido a Aguardando e libera a reserva, inclusive se o turno estiver em conferência ou o vínculo do entregador tiver sido revogado. Não movimenta recipientes fisicamente.
- `GET /shifts/{id}/orders?page=1`: fila atribuída, 20 pedidos por página, com detalhes preservados. A central exige `orders.read` e escopo da filial. O entregador exige `shifts.operate`, seu próprio turno e filial autorizada; não ganha acesso à consulta geral de pedidos ou aos pedidos de colegas.

Gravações bloqueiam na ordem pedido → filial → turno → vínculo. A filial/turno também serializam reserva e devolução de carga, evitando consumir o mesmo saldo em requisições concorrentes. IDs de operação mantêm reenvios idempotentes; o histórico registra atribuição/retirada, ator e motivo em coluna própria. O JSON existente permanece apenas como fotografia histórica do pedido. A proteção `protect_order_history` permite retirar atribuição sem modificar o conteúdo comercial; pedidos atribuídos precisam ser desatribuídos antes de edição/cancelamento. Encerrar um turno com pedidos atribuídos é bloqueado mesmo antes da conferência da carga.

No Vue: **Pedidos → Atribuir**, filtro **Atribuídos**, opção **Retirar Atribuição** e histórico em Detalhes. Sem GPS implementado, não há classificação por proximidade. No Flutter: **Meus Pedidos → Atualizar pedidos → Ver Detalhes**. A consulta é conectada e explícita; notificações, segundo plano, Em Entrega, Entregue, recebimentos e persistência/sincronização offline permanecem para a próxima etapa.

Backup anterior à atualização local: `work/checkpoints/2026-11-27-atribuicoes/before-migration.dump` (ignorado pelo Git).

Validação: suíte completa de 131 testes de integração aprovada, incluindo seis cenários novos de reserva, concorrência, devolução, revogação e FKs entre filiais. Flutter com análise sem avisos, 16 testes aprovados e APK debug compilado/instalado no emulador. Os 31 fluxos anteriores do navegador passaram; o novo fluxo de atribuição passou em execução isolada após separar sua identidade dos usuários compartilhados dos demais testes. Inclui erro 503 após gravação, reenvio sem duplicação, retirada com motivo, reserva insuficiente e layout em desktop/celular. Modelo EF sem alterações pendentes; constraints novas validadas, RLS forçado mantido e nenhum índice inválido no banco local.

## Viagens Parciais e Pendência de Carga — 28/11/2026

A migration `20261128125523_PartialOrderDispatches` separa o pedido comercial das viagens programadas. `order_dispatches` registra turno, filial, sequência da viagem, ator, data, identificação do veículo/entregador e retirada com motivo. `order_dispatch_items` conserva uma fotografia em colunas tipadas de produto/modalidade/preço/quantidade e recolhimento diferido. Não acrescenta JSON operacional. A referência histórica ao ID do item não bloqueia a edição comercial após retirar todas as viagens, pois o histórico preserva seus próprios dados.

FKs compostas mantêm pedido, viagem e turno na mesma empresa/filial. Índices cobrem a fila ativa por turno/data e a sequência por pedido. As tabelas novas possuem RLS forçada; itens não admitem alteração/exclusão, e viagens só admitem retirada com incremento de versão. O trigger de inclusão confere o item original e, sob bloqueio do pedido, impede quantidades distribuídas/recolhimentos acima dos totais acordados. A migração converte atribuições existentes em uma primeira viagem sem alterar o histórico original. Downgrade com programação parcial ou histórico de retiradas é recusado para evitar perda desses dados.

`assign` aceita quantidades parciais, múltiplas viagens no mesmo turno e turnos de entregadores diferentes da mesma filial. A atribuição é aceita com carga insuficiente. Apenas a carga física disponível é reservada; a demanda restante aparece como `pendingCargo`. A consulta usa uma janela PostgreSQL por turno/produto e ordem de atribuição, calculando a alocação antes da paginação. Dessa forma, nenhuma unidade física atende simultaneamente duas viagens e a falta de uma página não altera a alocação das demais. Carregamentos parciais não são bloqueados por demanda superior à carga; a reserva de itens existentes continua protegida contra devolução. Reposição e retirada de viagens recalculam automaticamente as pendências, sem saldos negativos nem alteração do pedido comercial.

As gravações continuam na ordem pedido → filial → turnos em ordem estável. A versão do pedido serializa divisões concorrentes; cada turno afetado também muda de versão. O histórico registra a fotografia da distribuição e da pendência no momento da ação. Reenvios retornam essa fotografia original; GET consulta a situação atual. Fechar qualquer turno que participe de uma viagem ativa é bloqueado, mesmo quando ele não for o primeiro entregador do pedido.

Na central, usar **Atribuir → Nesta Viagem**, depois **Nova Viagem** para as quantidades restantes. **Retirar Atribuição** admite uma viagem específica ou todas. Detalhes mostram as viagens, **Pendência de Carga** e **Falta Distribuir**. O Flutter identifica a viagem e recebe somente suas quantidades e instruções; o total exibido permanece o total geral do pedido. A execução/baixa de cada entrega e sua sincronização ainda dependem da próxima etapa operacional.

Backup anterior à atualização local: `work/checkpoints/2026-11-28-viagens/before-migration.dump`, ignorado pelo Git.

Validação desta evolução: 133 testes de integração, 32 fluxos de navegador e 16 testes Flutter aprovados; análise Flutter sem avisos, build Vue e APK debug concluídos. Inclui atribuição sem carga, reposições parciais, concorrência, viagens com dois entregadores, retirada de uma viagem, recolhimento sem duplicação e reenvio após resposta perdida. Migration local aplicada, modelo EF alinhado, RLS forçada e constraints/índices válidos. Bancos e papéis temporários removidos ao final.

## Entrega Parcial e Reposição entre Veículos — 29/11/2026

O entregador pode iniciar uma viagem com pendência de carga. A confirmação aceita apenas as quantidades efetivamente entregues, limitadas à carga física disponível para a viagem, preservando as reservas anteriores. Cada confirmação encerra aquela viagem e, com o turno aberto, prepara automaticamente outra com o saldo e a autorização de devolução posterior ainda não utilizada. A próxima viagem usa o UUID da confirmação para impedir duplicação no reenvio. Em turno já em conferência, o saldo fica livre para redistribuição pela central.

O pedido permanece **Em Entrega** após o início ou entrega parcial e só fica **Entregue** quando todos os itens forem confirmados. A central mostra o progresso por unidades e pode retirar uma continuação ainda não iniciada para atribuí-la a outro entregador da mesma filial. Recipientes e valores são registrados conforme a entrega real, sem repetir a baixa do estoque da base. O aplicativo projeta a continuação e a carga local na operação offline; páginas ausentes do cache mantêm a disponibilidade conservadora até a atualização conectada.

A migration `20261129061626_CargoReplenishments` acrescenta transferências entre veículos da mesma empresa e filial. Em **Turnos Operacionais → Carga → Movimentar Carga → Reposição entre Veículos**, a central informa a origem dos cheios e quantos vazios serão devolvidos a ela. A operação exige `inventory.manage`, versões das duas cargas, UUID/hash estáveis e bloqueios ordenados. Reservas existentes não podem ser consumidas pela transferência. O destinatário precisa de turno aberto e acesso operacional ativo; a origem pode estar em conferência.

`shift_cargo_transfers` possui colunas tipadas, FKs compostas por empresa/filial/produto, índices, RLS forçada e histórico imutável. Cada transferência exige duas movimentações opostas de carga, verificadas por trigger diferido no banco. A base não é movimentada nessa operação. Backup anterior à aplicação local: `work/checkpoints/2026-11-29-parciais/before-replenishments.dump` (211.728 bytes, ignorado pelo Git). Modelo EF sem alterações pendentes.

A navegação entre páginas da mesma empresa mantém a área atual montada durante a revalidação de contexto. Trocar de empresa continua limpando o contexto antes de consultar as novas permissões. Isso evita cancelar e recriar consultas da página durante a navegação, preservando a revalidação do acesso em cada rota.

Validação: 142 testes de integração aprovados; 40 testes locais Flutter aprovados, dois testes optativos contra API real não executados nesta rodada, análise Flutter sem avisos e APK debug instalado no emulador. Build Vue aprovado. A suíte do navegador aprovou 32 de 33 cenários, incluindo o novo fluxo completo de entrega parcial/reposição, isolamento entre empresas, revogação e telas pequenas. O cenário de clientes aguardou uma resposta após cancelar uma busca e falhou por tempo; passou na repetição isolada sem alterar o código de clientes. Os testes usaram bancos descartáveis. No Android, foi conferido que uma viagem real com carga insuficiente habilita **Iniciar Entrega**, sem iniciar nem confirmar entregas reais para teste. API e central locais permaneceram disponíveis.


## Pendência de Entrega e Interface do App — 30/11/2026

A API acrescenta `deliveryProgress` aos detalhes/resumos dos pedidos, à fila do entregador e ao recibo de início/confirmação. O progresso agrega as quantidades confirmadas por item em todas as viagens do pedido e informa os produtos restantes, independentemente da carga física. A consulta paginada do entregador agrega antes da paginação, mantendo os detalhes das viagens restritos ao próprio turno. Os campos são aditivos e calculados; não há nova coluna nem migration.

A central distingue **Pendência de Entrega** e **Pendência de Carga** na fila e nos detalhes. Reposição elimina somente a falta de carga; a pendência de entrega só termina após confirmar todas as quantidades. A próxima viagem de um pedido parcialmente entregue aparece no Flutter como **Continuação Pendente**, com botão **Iniciar Continuação**, que abre a confirmação habitual. Os cards mostram cliente, situação, produtos pendentes e itens da viagem em áreas separadas; viagens concluídas ficam abaixo das ativas. O cache preserva o progresso e o atualiza ao confirmar offline.

O card **Turno Operacional** é expansível e começa recolhido quando há pedidos. O resumo conserva situação, veículo e totais de carga. Expandir revela os saldos por produto e as ações existentes; recolher não altera a operação. Sem pedidos, o detalhamento inicia aberto.

Validação: build .NET sem avisos/erros; 25 testes de integração de pedidos/atribuição aprovados, incluindo saldo preservado após repor e progresso com entregadores diferentes sem expor suas viagens; 42 testes locais Flutter aprovados e análise estática sem avisos. Build Vue e três cenários de navegador de pedidos/atribuição/entrega parcial aprovados. Os seletores antigos das listas foram ajustados para distinguir pendência de carga e de entrega. APK debug recompilado para o emulador com acesso e dados locais preservados.

## Checkpoint da Operação Integrada — 09/12/2026

Ponto recuperável identificado pela tag `checkpoint/mapa-operacao-2026-12-09`. Inclui backend, central Vue, app Flutter, migrations, testes e documentação no estado atual: estoque e carga dos turnos, entregas parciais, pagamentos e devoluções pendentes, localização dos endereços e acompanhamento dos entregadores por SignalR com contingência HTTP.

O mapa da central possui marcadores por tipo de veículo, identificação dos entregadores e dos pedidos/clientes, altura ajustada à janela até 15 px acima do rodapé e carga em posse expansível. A atribuição ocorre na coluna lateral em três etapas, com sugestão por carga completa e proximidade, seleção pelo marcador, quantidades e conferência final. A tela Pedidos conserva a modal compartilhada.

Última validação do fluxo de atribuição: compilação Vue aprovada e dois testes de navegador aprovados em banco descartável, cobrindo a modal existente e o painel lateral, divisão entre entregadores, seleção no mapa, telas pequenas e repetição após resposta perdida sem duplicar a viagem. As validações anteriores de backend, Flutter e mapas estão descritas nas respectivas seções e em `mapa-operacao.md`; a suíte completa não foi repetida para criar este checkpoint.

Os arquivos locais ficam em `work/checkpoints/2026-12-09-mapa-operacao/`: `source.zip` com o código versionado, `database.dump` em formato custom PostgreSQL, `database-verification.json` e `manifest.json` com commit, tag e hashes SHA-256. O backup foi restaurado com sucesso em outro banco temporário, com 36 tabelas públicas e 28 migrations; esse banco de conferência foi removido após a verificação.

O checkpoint é local. Credenciais, `.env`, certificados, dependências, builds e dados privados do backup permanecem fora do Git. Para recuperar, extrair o código em outra pasta e restaurar o dump primeiro em um banco novo, usando os papéis e a configuração local descritos neste documento; não sobrescrever a base em uso para conferir a cópia.

## Rota no App do Entregador — 09/12/2026

O app oferece **Ver Rota** nos pedidos ativos e nos detalhes. A tela mostra mapa nativo com OpenFreeMap, o destino já confirmado, o marcador do veículo e o percurso calculado pelo backend. Reutiliza o GPS do turno e os limites de recálculo de 100 m/30 segundos; sair da tela não interrompe o acompanhamento da central. Google Maps e Waze ficam disponíveis para orientação por voz, abrindo somente após a escolha do entregador.

O endpoint próprio de viagem exige propriedade do turno/atribuição e `shifts.operate`, preservando a separação das permissões da central. O destino é incluído no cache existente e preservado nas continuações de entregas parciais; não há migration, geocodificação adicional ou chave do provedor no APK. Trocas de contexto e respostas atrasadas são descartadas, e uma falha transitória conserva a rota atual identificada como leitura anterior.

Validação: 91 testes Flutter aprovados, dois cenários opcionais de API real não executados, análise estática limpa e 46 testes de API de rotas/atribuição aprovados em bancos temporários. O teste Android nativo usa dados fictícios e launcher simulado, conferindo mapa, camadas, marcadores e GPS sem modificar pedidos, cargas ou entregas reais. Detalhes em `src/mobile/README.md` e `docs/mapa-operacao.md`.

## Revisão do Fluxo da Central ao App — 09/12/2026

A revisão cobriu criação e atribuição de pedidos, reserva e reposição de carga, destino e rota, confirmação parcial, pagamento posterior, recolhimento de recipientes e falhas de comunicação. Foi corrigido um caso no Flutter em que atualizar o turno durante o cálculo da rota fazia uma viagem válida ser tratada como acesso indisponível. A resposta anterior é descartada com uma mensagem de recálculo; o destino permanece disponível. Logout e mudança de contexto continuam protegidos.

O novo `scripts/test-mobile-flow.ps1` executa `real_delivery_flow_test.dart` contra a API real em banco temporário. O teste cria e atribui um pedido com três unidades, identifica carga insuficiente, repõe a carga e calcula uma rota com pontos fictícios. Depois confirma uma unidade, perde a resposta já gravada no PostgreSQL e reinicia a sessão offline. Ao recuperar a conexão, reenvia o mesmo identificador e conclui as duas unidades restantes, recolhendo também o recipiente pendente. Confere duas viagens e duas movimentações de entrega, carga final de zero cheios e três vazios, R$ 360,00 entregues, R$ 240,00 recebidos e nenhum recipiente pendente. O saldo financeiro de R$ 120,00 permanece devido. Rotas de viagens concluídas e acesso entre empresas são recusados.

O provedor de rotas deste cenário só é ativado em `BrowserHost --mobile-flow`, sem chamadas externas, credenciais de provedor ou dados operacionais reais. O script encerra o host e remove o banco/papel gerados. Os testes web de pagamentos passaram a usar celulares e IPs de teste distintos dos de atribuição no mapa, eliminando a colisão entre as duas preparações.

Validação: 70 testes de API, 92 testes Flutter locais, um cenário Flutter/API/PostgreSQL, oito fluxos distintos de navegador e seis testes unitários web aprovados. Os fluxos de navegador incluem recuperação após queda de SignalR, contingência de 10 segundos, criação/atribuição, entrega parcial, rota e baixa de pagamentos/recipientes. Na suíte Flutter comum, os três cenários de API real ficam desabilitados; o novo cenário integrado foi executado separadamente. Os outros dois cenários opcionais de autenticação não foram repetidos nesta revisão.

Build Vue aprovado, análise Dart sem apontamentos e APK normal recompilado/instalado no emulador com `install -r`, preservando os dados do app e restaurando o encaminhamento da API local. Confirmada a ausência de bancos `onentrega_test_*` após os testes; a base de desenvolvimento não foi usada para criar ou confirmar entregas nesta revisão.

## Índices e Constraints da Operação — 09/12/2026

A migration `20261209193219_OperationIndexIntegrityReview` acrescenta um índice parcial para o histórico de viagens concluídas do turno e seis checks que recusam valores monetários `NaN` em SQL direto. PKs, FKs compostas, unicidades e RLS foram preservados; não foram criados índices sobre colunas de GPS. Os índices existentes atenderam à seleção principal do mapa e da fila ativa nos planos sintéticos examinados.

Validação: 93 cenários de integração selecionados aprovados, incluindo rollback/reaplicação, e modelo EF alinhado. A migration foi ensaiada numa restauração do banco antes de ser aplicada localmente, com backup e comparação de contagens/hashes das 35 tabelas de dados. O esquema final possui 138 índices, 70 FKs com apoio e 44 checks, sem índices/constraints inválidos. A API foi reiniciada e ficou saudável. Relatório e limites em [Revisão do Banco — 09/12/2026](revisao-banco-2026-12-09.md).

## Carga Simulada da Operação — 09/12/2026

O novo `scripts/test-load.ps1` executa uma API Kestrel HTTPS em Release e um gerador separado contra banco/papel temporários. O cenário completo passou com 100 empresas, 100 centrais e 300 entregadores, incluindo GPS a cada 2 segundos, 400 ciclos de pedido/entrega, 400 reenvios de confirmação, contingência HTTP de 10 segundos e reconexão de 400 sockets. Foram aceitas 33.450 posições novas; os 32.550 eventos esperados com SignalR chegaram às empresas corretas, e 300 posições antigas foram impedidas de sobrescrever a localização recente. A base de desenvolvimento não foi usada para as operações do teste.

O GPS teve p95 de 29,8 ms na etapa isolada e 199,2 ms com operações simultâneas. O ciclo completo teve p95 de 2,88 s e máximo de 4,89 s; houve pico isolado de GPS de 2,41 s. Não foram observados erros EF ou deadlocks; a etapa combinada aumentou o uso de CPU e as conexões do banco. O teste foi local e curto, com dados fictícios e sem renderização de 400 interfaces ou validação em celulares físicos. Método em [Testes de Carga](testes-carga.md) e evidências/limites no [Resultado da Execução](resultado-teste-carga-2026-12-09.md).

## Itinerário Compartilhado — 09/12/2026

Central e app passaram a compartilhar a sequência das viagens ativas de cada turno. A central define a ordem inicial e o entregador também pode alterá-la. A aba **Itinerário** no mapa e **Meu Itinerário** em Meus Pedidos mostram as paradas numeradas, com setas de reordenação e salvamento explícito. A rota respeita a sequência salva; Google Maps/Waze recebem a próxima parada. Novas atribuições e continuações parciais entram no fim; concluídas/retiradas saem da lista. Não há otimização automática nem alteração da prioridade das reservas de carga. [Regras, acesso e limites](mapa-operacao.md#itinerário-com-várias-paradas--09122026).

A migration `20261209211149_ShiftItineraries` foi aplicada localmente após backup em `work/itinerary-2026-12-09/before-migration.dump`. A comparação de contagens/hashes das 35 tabelas de dados anteriores não encontrou divergências. A nova tabela está vazia até o primeiro salvamento de ordem e possui FK composta, posição única por turno e RLS forçado; o modelo EF não apresenta mudanças pendentes. A base local ficou com 30 migrations; os totais do relatório anterior do banco continuam sendo evidência daquele ponto no tempo.

Validação: os 216 testes da suíte de integração da API passaram, incluindo ordem compartilhada, reenvio seguro, conflito, isolamento, revogação, mesmo endereço e continuação parcial. Passaram os dois fluxos de navegador selecionados (itinerário e rota existente), os seis testes unitários web e o build Vue. O teste nativo Android conferiu três marcadores numerados, reordenação/salvamento, movimento do GPS, interação com o mapa e navegação externa somente até a próxima parada. Os testes usaram dados fictícios, bancos descartáveis e provedor de rota simulado; não consumiram geocodificação/roteamento externo de clientes reais. A renderização usa os ícones Flutter projetados pelo MapLibre, em uma chamada nativa por lote, evitando dependência dos sprites/fontes do mapa base.

O simulador de carga foi atualizado para reconhecer `ItineraryChanged` e conferir seu isolamento, e seu build passou. O cenário de 100 empresas não foi repetido nesta etapa e seus resultados anteriores não certificam o novo fluxo de itinerários. Permanecem pendentes a validação em aparelho físico e o dimensionamento na infraestrutura de hospedagem.

## Produtos Comuns e Pedidos Mistos — 09/12/2026

A migration `20261209233703_StandardProducts` acrescenta `kind` e `unit_price` ao catálogo e a modalidade `unit` aos itens/viagens. O padrão `container` preserva os produtos existentes; `standard` usa preço próprio e não possui modalidades de recipiente. O saldo existente `full_quantity` representa unidades para esse tipo, acompanhado por `productKind` nas respostas e no cache. Foram preservadas as chaves, os índices, a ordem de reserva, os identificadores de reenvio e as políticas de acesso por empresa/filial.

Checks validam o tipo e os preços; triggers sob os privilégios do chamador protegem a imutabilidade do tipo, a modalidade do item e a ausência de vazios em saldos/movimentos/transferências e de pendências de recipiente para produtos comuns. Não há trigger no caminho de gravação do GPS. A reversão recusa bancos que já contenham produtos comuns, evitando reinterpretar suas unidades como recipientes. A API também valida essas regras e retorna erros antes de gravar. As consultas dos saldos/movimentos continuam respeitando as permissões e o RLS existentes.

O backup anterior foi restaurado em um banco descartável, migrado e comparado por contagens/hashes dos dados existentes. Depois de novo backup, a migração foi aplicada localmente com a API brevemente parada; a comparação dos dados anteriores permaneceu igual, desconsiderando somente os dois novos campos do catálogo e o registro da migration. A base passou a 31 migrations e não apresentou índices ou constraints inválidos. Evidências e backups privados: `work/standard-products-2026-12-09/`, fora do Git.

Validação: suíte completa de 220 testes da API aprovada, seguida por um cenário adicional aprovado de transferência de unidades entre entregadores, pendência de carga e representação no mapa. Suíte Flutter com 108 testes aprovada e três cenários externos opcionais ignorados; análise estática limpa. Os três testes novos de produtos comuns foram repetidos após reforçar a recusa de devoluções indevidas no app. Foram aprovados sete testes unitários web e três fluxos distintos no navegador: dois de catálogo existente e o novo de cadastro, estoque em unidades e pedido misto. O teste novo teve seus seletores/preenchimento de campo obrigatório corrigidos antes da aprovação; não foram alteradas regras para acomodar o teste. Capturas fictícias: `work/qa/produto-comum-*`.

Build Vue e APK aprovados, modelo EF alinhado à migration e APK normal instalado com `install -r`, preservando os dados do emulador. API e central responderam HTTP 200. Os testes usaram bancos descartáveis e não consumiram geocodificação/rotas de clientes reais. Não houve nova execução do teste de carga nem validação em celular físico nesta etapa.

A verificação final do Flutter passou com 97 testes e análise estática sem apontamentos; três cenários opcionais com dependências externas ficaram ignorados. O APK normal foi recompilado e instalado com `install -r`, preservando os dados do emulador e restaurando o encaminhamento para a API local. API e central responderam HTTP 200; não restaram bancos/papéis temporários de teste nem servidor na porta 7243. Evidências locais desta etapa: `work/itinerary-*.log`, `work/itinerary-2026-12-09/` e capturas `work/qa/itinerario-*`, ignoradas pelo Git.

## Localização Persistida das Filiais — 10/12/2026

`20261210045611_UnitLocations` acrescenta quatro campos opcionais à unidade: latitude, longitude, provedor e data de confirmação. O check `ck_unit_location` aceita ausência completa ou coordenadas válidas com provedor e endereço estruturado. Não há preenchimento automático de coordenadas antigas nem alteração de chaves, índices, permissões ou políticas RLS.

**Unidades → Editar → Localizar no Mapa** reaproveita o endereço e o CEP existentes. Confirmar guarda o ponto no formulário; salvar a unidade o persiste. A busca exige `units.manage`, filtra pelo CEP e admite ajuste manual. Mudança física do endereço invalida o ponto no cliente e no servidor; nome e versão concorrente são tratados separadamente. A central recebe a base no mapa da filial autorizada; o app a recebe na projeção existente do turno, sem consulta adicional no caminho de GPS, e mantém compatibilidade com caches antigos.

A migração foi aplicada localmente após backup em `work/unit-locations-2026-12-10/before-migration.dump`, com a API parada. Contagens e hashes de todas as tabelas anteriores permaneceram iguais, excluindo apenas os quatro novos campos e o registro da migration. A base passou a 32 migrations, o check está validado e o modelo EF não apresenta mudanças pendentes.

Validação: 12 cenários distintos selecionados da API (filial, endereços de clientes e mapa), sete testes unitários web, build Vue e dois fluxos de navegador aprovados. No Flutter, 112 testes locais aprovados, três opcionais externos ignorados e análise estática limpa. Os dois cenários nativos Android conferiram a base com e sem GPS, o enquadramento, a reordenação e a abertura da rota individual. O primeiro teste da API teve sua comparação de data ajustada à precisão armazenada pelo PostgreSQL; o teste nativo precisou delimitar o mapa da página de rota durante a transição de navegação. As repetições passaram sem alterar as regras do produto.

As buscas e coordenadas dos testes usaram dados fictícios e bancos descartáveis; não houve consumo de geocodificação/rotas de clientes reais. Capturas: `work/qa/mapa-filial.png` e `work/qa/app-filial-itinerario.png`. Logs: `work/unit-location-*.log`. O marcador da filial é referência visual e não adiciona retorno à rota. A verificação desta etapa não substitui ensaios em celular físico ou novos testes de carga.

API e central reiniciadas e respondendo HTTP 200. APK normal recompilado e instalado com `install -r`, preservando os dados do emulador e restaurando o encaminhamento à API local. Não restaram bancos/papéis temporários nem servidor de teste na porta 7243.

## Revisão para o Piloto — 11/12/2026

O [relatório da revisão](revisao-piloto-2026-12-11.md) registra as correções e evidências atuais. O runtime/ASP.NET Core e os pacotes Microsoft/EF foram atualizados para 10.0.16, com SDK 10.0.405 e ferramenta EF correspondente. A API passou a invalidar imediatamente sessões antigas após troca de senha e a reconhecer protocolo/IP encaminhados somente pelos proxies explicitamente autorizados. A saída da Central trata o encerramento de sessões expiradas com CSRF renovado.

A auditoria de índices, constraints e RLS e o ensaio de backup/restauração em cópia descartável não exigiram migrations ou alterações em dados operacionais. A composição Docker/Caddy da VPS, o domínio HTTPS e o APK assinado são a próxima etapa; o compose existente permanece destinado ao PostgreSQL local.
