# Checkpoint e Revisão de Segurança — 26/11/2026

## Resultado

A revisão do código e os testes executados não identificaram acesso indevido de uma empresa aos dados operacionais de outra nos cenários cobertos. Foram corrigidas lacunas na verificação da credencial PostgreSQL, na política de cache e nos cabeçalhos HTTP. Também foram removidos trechos comprovadamente sem uso.

Esta é uma revisão local da implementação atual, acompanhada de testes reproduzíveis. Não equivale a um teste de invasão externo nem à aprovação de uma infraestrutura de produção ainda não configurada. O escopo compreende administração, autenticação, empresas, unidades, equipe, clientes, catálogo, veículos, estoque da base, recipientes e fila/histórico de pedidos. Flutter, jornadas e distribuição de entregas continuam como próximos módulos.

## Checkpoint Recuperável

- Código anterior à revisão: commit `fa9b7423608bc769751527ef77f64e22aba326d0`, tag `checkpoint/pre-revisao-2026-11-26`.
- Código com as correções desta revisão: tag `checkpoint/revisado-2026-11-26`; arquivo e manifesto próprios em `work/checkpoints/2026-11-26-revisado`, com referência ao dump já verificado.
- Arquivos locais: `work/checkpoints/2026-11-26-pre-revisao/source.zip`, `database.dump` e `manifest.json`.
- Cópia PostgreSQL em formato custom, restaurada com sucesso em **outro banco temporário**, com 29 tabelas públicas conferidas. Somente esse banco temporário foi removido depois do teste; o banco da operação foi preservado.
- O manifesto registra os hashes SHA-256 dos dois arquivos e o resultado da restauração. O código e o banco foram preservados antes das correções desta revisão.
- Segredos locais, certificados, chaves de sessão, dependências e arquivos gerados não integram o código versionado. O dump contém os dados locais e permanece fora do Git, em `work`.

Para recuperar, consultar a tag ou extrair o arquivo de código em uma pasta separada. Restaurar o dump primeiro em um banco novo; a verificação realizada não depende de sobrescrever a base existente. O checkpoint é local: ainda não existe cópia remota configurada por esta revisão.

## Isolamento Entre Empresas

Foram conferidas as seguintes camadas:

1. **Autorização na API:** rotas operacionais agrupadas sob `/api/v1/tenants/{tenantId}`, com autenticação, vínculo ativo, empresa ativa e permissões por perfil. Alterar a URL, o corpo ou um cabeçalho não concede acesso a outra empresa.
2. **Contexto por requisição:** `TenantScopeFilter` estabelece o usuário, valida o vínculo e seleciona a empresa em uma transação. `TenantContext` não permite trocar de empresa dentro da mesma requisição.
3. **Entity Framework:** filtros globais nas entidades de empresas, validação de gravações e relacionamentos compostos que incluem a empresa. Consultas que ignoram filtros foram examinadas nos fluxos administrativos e de descoberta de vínculos.
4. **PostgreSQL:** as **21 tabelas vinculadas a empresas** têm RLS habilitado e forçado. O contexto usa `set_config(..., true)`, limitado à transação, para evitar transportar a empresa anterior ao reutilizar uma conexão.
5. **Filiais:** unidades autorizadas são verificadas pela aplicação nos veículos, estoque, recipientes e pedidos. O RLS examinado isola empresas; ele não substitui as verificações de permissão e filial feitas nos endpoints.
6. **Navegação:** troca de contexto e descarte de consultas anteriores no Vue foram examinados. A autorização efetiva permanece no servidor.

As 21 tabelas conferidas: `tenants`, `units`, `tenant_memberships`, `membership_units`, `tenant_roles`, `role_permissions`, `membership_roles`, `audit_events`, `vehicles`, `customers`, `customer_addresses`, `catalog_products`, `legacy_products`, `legacy_stock_items`, `unit_stock_balances`, `unit_stock_movements`, `customer_container_debts`, `customer_container_entries`, `orders`, `order_items` e `order_events`.

A identidade de login é global por decisão do produto: uma pessoa pode ter vínculos em várias empresas. A descoberta dos próprios vínculos e o diretório administrativo da plataforma são acessos deliberados e restritos. Isso não concede a uma empresa acesso aos clientes, pedidos ou estoques de outra. Perfis, unidades e nome do vínculo são tratados no contexto da empresa; revogar um vínculo não revoga os demais.

## Achados e Correções

| Achado | Avaliação | Correção e evidência |
| --- | --- | --- |
| A proteção de inicialização verificava a propriedade apenas da tabela `units`; não rejeitava outras propriedades, associação a papéis elevados ou novas tabelas sem RLS forçado. | Média, dependente de configuração insegura do banco. A credencial local examinada já era limitada. | `DatabaseSafety` agora rejeita privilégios administrativos, associação a esses papéis, propriedade de qualquer tabela pública e tabelas de empresas sem RLS habilitado e forçado. Testes reproduziram configurações antes aceitas e passaram após a correção. |
| Uma concessão acidental de `TRUNCATE` não era detectada. | Média, dependente de concessão indevida. A credencial local não possuía esse privilégio. | A inicialização também rejeita `TRUNCATE` nas tabelas públicas. Teste próprio cobre essa concessão. |
| Várias respostas da API não informavam `Cache-Control: no-store`. O Vue já solicitava ausência de cache, mas isso não cobria outros consumidores. | Média, risco de armazenamento de respostas com dados pessoais ou operacionais. | Política central de `no-store` em `/api`, inclusive respostas de erro. Testes cobrem unidades, clientes, catálogo, rota inexistente e acesso sem autenticação. |
| Faltavam cabeçalhos centralizados de proteção do navegador no host da aplicação. | Média, defesa adicional contra enquadramento da página, interpretação indevida de conteúdo e execução de scripts não autorizados. | CSP com origens explícitas, `frame-ancestors 'none'`, `X-Frame-Options: DENY`, `nosniff`, política de referência e permissões. HSTS habilitado fora dos ambientes Development e Testing. |
| Havia condições sem caminho de execução e estilos de menus antigos. | Baixa, manutenção. | Removidos o ramo não utilizado de criação de identidade, condições redundantes no seletor de empresa e estilos dos antigos menus indisponíveis. |

RLS não restringe todas as operações administrativas: proprietários, superusuários e papéis com desvio de RLS exigem cuidado, e `TRUNCATE` não é filtrado por linha. Esse é o motivo dos reforços de inicialização. Referência: [documentação PostgreSQL 18 sobre RLS](https://www.postgresql.org/docs/18/ddl-rowsecurity.html).

A política CSP permite scripts, estilos e fontes do próprio host e consultas à ViaCEP. Ela se aplica ao conteúdo servido pela API, incluindo a central compilada. O servidor de desenvolvimento Vite em `5173` serve seu próprio HTML e não herda automaticamente os cabeçalhos da API para essa página. Ao publicar o front em outro host, reproduzir e validar a política nesse host. Referência: [Content-Security-Policy na MDN](https://developer.mozilla.org/en-US/docs/Web/HTTP/Reference/Headers/Content-Security-Policy).

## Autenticação e Código Preservados

- Cookies de sessão com `HttpOnly`, `Secure` e `SameSite=Strict`; validação CSRF nas operações sem bearer válido, inclusive entradas de autenticação.
- Um bearer inválido junto de um cookie não evita a exigência de CSRF; teste específico confirmou a rejeição.
- Contas inativas são revalidadas no servidor. A administração da plataforma exige conta administrativa ativa; ela não recebe vínculo operacional automático com uma empresa.
- Limite existente de cinco requisições de autenticação por minuto por IP preservado. Esta revisão não alterou o comportamento de bloqueio de contas nem limitou a operação autenticada.
- Senhas continuam geridas pelo ASP.NET Core Identity com hash, sem armazenamento de senha em texto pelo código revisado. Nenhuma credencial pessoal foi exibida ou redefinida durante a revisão.
- Sem uso de `v-html`, armazenamento persistente de credenciais no front ou SQL montado com valores fornecidos pelo usuário nos caminhos examinados.

As migrations, tabelas `legacy_*`, contratos ainda exercitados e scripts de provisionamento foram preservados. Eles mantêm histórico de atualização, migração de dados e compatibilidade; ausência na interface atual não é prova de que podem ser excluídos. O TypeScript estrito verifica símbolos locais e parâmetros sem uso; isso complementa a revisão, sem provar a inexistência de todo código obsoleto.

## Validação

| Verificação | Resultado |
| --- | --- |
| Suíte de backend anterior às alterações | 97 testes aprovados |
| Suíte de backend após alterações | **108 testes aprovados**, nenhum ignorado ou com falha |
| Novos testes de integração desta revisão | 11 casos, incluindo quatro variações de resposta HTTP |
| Build Vue e TypeScript estrito | Aprovado |
| Fluxos existentes de navegador | **29 testes aprovados**, nenhum com falha |
| Teste adicional de CSP no navegador | **1 teste aprovado**: login carrega, script inline é bloqueado e resposta 401 não permite cache |
| Dependências npm, incluindo desenvolvimento | Nenhuma vulnerabilidade conhecida reportada por `npm audit` em 26/11/2026 |
| Dependências NuGet, incluindo transitivas | Nenhum pacote vulnerável reportado na consulta dos sete projetos em 26/11/2026 |
| Restauração da cópia de segurança | Aprovada em banco separado, 29 tabelas públicas |

Os novos testes tentam acessar rotas e IDs de outra empresa, enviar empresa forjada no corpo/cabeçalho, devolver recipiente ligado a outra empresa e criar pedido com cliente/endereço estrangeiros. Também exercitam a credencial limitada por SQL nas 21 tabelas, sem contexto e com contexto de outra empresa, verificam reutilização de conexão, perfis distintos de uma identidade compartilhada e revogação independente de vínculos.

Os testes usam bancos e papéis temporários próprios. Logs e resultados locais estão em `work/security-*.log`, `work/security-*-audit.json` e `work/test-results`. Os resultados de dependências representam os avisos conhecidos nas fontes consultadas nessa data.

Comandos para repetir a validação, com PostgreSQL local disponível e a API de desenvolvimento parada para evitar arquivos de build em uso:

```powershell
.\scripts\test-backend.ps1
npm run build --prefix src/web
.\scripts\test-web.ps1
npm audit --prefix src/web
.\scripts\dotnet.ps1 list src/backend/OnEntrega.sln package --vulnerable --include-transitive
```

## Antes da Publicação Externa

A revisão não encontrou impedimento de isolamento nos fluxos testados para continuar o desenvolvimento. A publicação exige configurar e validar o domínio real, HTTPS, hosts permitidos, proxy confiável quando houver, armazenamento protegido das chaves de sessão e cópias de segurança fora da máquina local. Confirmar também a troca de qualquer senha inicial de desenvolvimento e retirar segredos de bootstrap que já cumpriram sua função.

O comportamento de HSTS deve ser verificado no domínio HTTPS publicado: localhost é excluído pelo comportamento padrão do ASP.NET Core. Referência: [HTTPS e HSTS no ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/security/enforcing-ssl?view=aspnetcore-10.0).

Ao implementar Flutter, jornadas, distribuição, sincronização ou processos em segundo plano, repetir os testes de isolamento para cada nova rota e garantir contexto explícito da empresa também fora das requisições web. A revisão atual não certifica funcionalidades futuras.
