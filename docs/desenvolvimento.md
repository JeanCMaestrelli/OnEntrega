# OnEntrega — Execução e estado da implementação

## Implementação atual

- Solução .NET 10 LTS com Api, Application, Domain, Infrastructure e Contracts.
- Entity Framework Core e Npgsql, com migrations `InitialAccess`, `TenantRowSecurity`, `TenantDiscovery`, `StructuredUnitAddress` e `TenantLegalName`.
- Identidades globais usando ASP.NET Core Identity. A plataforma provisiona o responsável inicial; administradores da empresa cadastram sua equipe por uma rota autenticada e limitada à própria empresa. O registro genérico do Identity permanece restrito à plataforma.
- Cadastro de empresa com primeira unidade, responsável e perfis iniciais.
- Consulta, criação e edição de unidades, incluindo versão para detectar edição concorrente.
- Cadastro e edição de veículos por filial, com placa normalizada única na empresa, situação ativo/inativo e versão otimista. Migration `FleetVehicles` com RLS e permissões para papéis existentes.
- Cadastro de clientes por empresa, endereços de entrega com principal/complemento/referência, telefone compartilhado com aviso e pesquisa paginada. Migration `CustomerRegistry` com RLS e FK composta de endereço/cliente.
- Endereço estruturado opcional em unidades, com CEP, rua, número, bairro, cidade e UF; o cadastro da primeira unidade usa esses campos e consulta ViaCEP.
- Vínculos de usuários com empresa, perfil e unidades autorizadas; revogação de vínculo.
- Perfis Administrador, Atendente e Entregador. Nesta etapa, as permissões cobrem unidades, vínculos, veículos e clientes; os demais módulos serão acrescentados depois. Administradores gerenciam veículos nas unidades autorizadas; atendentes têm somente leitura dos veículos. Administradores e atendentes cadastram clientes; pagamento posterior exige permissão específica e escopo de todas as unidades.
- Filtros de consulta, validação de escrita, FKs compostas e RLS no PostgreSQL.
- Auditoria mínima das alterações operacionais implementadas.
- Testes de integração usando PostgreSQL real, banco temporário e papel de acesso limitado.
- Central Vue 3 com TypeScript e Vite: login, empresas disponíveis, visão geral, unidades, equipe e administração da plataforma.
- Testes no Chromium contra a API e PostgreSQL reais, com dados temporários e telas responsivas.

Os demais documentos descrevem o produto completo e a arquitetura desejada; não indicam que todos os módulos de entrega já existam. O estoque na base, o catálogo, os recipientes e a fila de pedidos estão descritos nos guias específicos da central. A [interface Flutter](../src/mobile/README.md) já possui login por celular, seleção de empresa/filial e abertura/solicitação de fechamento de turno pela API real. A central consulta e confere os turnos. Distribuição/entrega, carga em veículos e sua conferência calculada, persistência/sincronização móvel, cobrança de assinaturas e agente de WhatsApp permanecem para os próximos módulos. O funcionamento da central está em [Central web](central-web.md).

## Requisitos e versões

SDK fixado em `global.json`: 10.0.404, com atualização de patch permitida. Dependências diretas Microsoft/EF Core: 10.0.15; provedor PostgreSQL: 10.0.3. A versão do provedor não precisa ter o mesmo patch do EF, mas precisa ser compatível com sua versão principal.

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
.\scripts\configure-platform-admin.ps1 -Email 'contato@example.invalid' -GeneratePassword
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

Tokens devem ser mantidos no armazenamento seguro do aplicativo quando o cliente móvel for implementado. Logout remove a sessão em cookie; clientes bearer também precisam descartar seus tokens. Revogar vínculo ou desativar conta bloqueia novas chamadas operacionais, pois o servidor revalida usuário e vínculo em cada requisição.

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

1. Acrescentar convite seguro e recuperação de conta para usuários com celular.
2. Turnos operacionais seguindo as mesmas regras de tenant. Clientes, veículos e catálogo já estão disponíveis; o vínculo do entregador será feito no turno.
3. Evoluir o estoque de base já entregue para reservas, carga dos veículos e transferências com concorrência e histórico.
4. Fluxo de pedido/entrega/recebimento e sincronização do aplicativo.
5. Expandir a central Vue, construir o aplicativo Flutter e validar a operação em campo.

As decisões funcionais ainda em aberto estão na especificação. A estrutura inicial não autoriza presumir regras de crédito, capacidade de veículos ou cobrança recorrente que não foram definidas.


Portais separados: `/adm` (proprietário e equipe interna), `/adm/empresas` (empresas contratantes), `/adm/equipe` (administradores internos) e `/entrar` (distribuidoras). Consulte `central-web.md` para as permissões e os limites da sessão compartilhada. `GET/POST /api/v1/platform/team` requerem PlatformAdmin. Contas administrativas não podem ser responsáveis ou integrantes de uma distribuidora nos novos vínculos.


Usuários das empresas agora usam nome e celular único de 11 dígitos; o login da central é por celular e senha. A equipe da plataforma continua com e-mail. Consulte `central-web.md`, seção “Usuários das empresas: nome e celular”, para os contratos atualizados e a conclusão de cadastros antigos. A migration `CompanyUserPhone` adiciona o nome e o índice único de celular.

Edição das empresas: `GET/PUT /api/v1/platform/tenants/{id}` exigem PlatformAdmin. O PUT recebe `name`, `legalName`, `isActive` e `expectedVersion`; a migration `TenantVersion` inicializa os cadastros existentes em 1 e habilita controle de concorrência. Alterações são auditadas. A modal e a política de suspensão estão descritas em `central-web.md`.

Catálogo implementado em cadastro único: a migration UnifiedProductSales cria catalog_products com RLS, preços independentes de Carga, Recipiente + Carga e Somente Recipiente, preservando os registros anteriores em tabelas de arquivo. Administradores com acesso a todas as unidades gerenciam preços; atendentes consultam. Preços nulos desabilitam modalidades. Os contratos e a migração dos cadastros estão detalhados em central-web.md; regras operacionais futuras em especificacao-v1.md. O estoque de base foi acrescentado pela migration UnitStock; pedidos e conferência de jornada permanecem para as próximas etapas.

Validação desta revisão: build Vue, 75 testes de integração e 25 fluxos de navegador aprovados. Migration local aplicada com RLS conferido e serviços HTTPS em execução.

Estoque de base implementado: migration UnitStock, GET de saldos/histórico e POST de movimentação com motivo, versão e identificador de operação. Leia central-web.md para contratos, permissões, concorrência e repetição segura. Validação atual: build Vue, 82 testes de integração e 27 fluxos de navegador aprovados; dois fluxos de estoque revalidados após ajuste de aviso na modal. Migration local aplicada e serviços HTTPS em execução.
