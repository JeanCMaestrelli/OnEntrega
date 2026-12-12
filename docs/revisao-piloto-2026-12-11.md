# Revisão para o Piloto — 11/12/2026

## Escopo

Revisão do PostgreSQL, API .NET, Central Vue e aplicativo Flutter: pedidos, viagens parciais, estoque/carga, recipientes, recebimentos, financeiro, itinerários, localização e avisos. A validação usa as suítes e os recursos locais disponíveis. Publicação na VPS e testes em aparelhos físicos são etapas posteriores.

## Correções

### Dependências do Backend

A auditoria NuGet apontou os avisos de negação de serviço [CVE-2026-136581](https://github.com/advisories/GHSA-47j5-f64q-w7xc) e [CVE-2026-133289](https://github.com/advisories/GHSA-fq9x-gv3c-8fxr) nas dependências Identity/ASP.NET Core 10.0.15, corrigidos na linha 10.0.16. Foram atualizados o runtime, as referências Microsoft/EF Core, o SDK local para 10.0.405 e a ferramenta EF. O provedor Npgsql permanece 10.0.3, compatível com EF Core 10. A auditoria posterior não apontou pacotes vulneráveis.

Versões conferidas nos [metadados oficiais da Microsoft](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json). O projeto continua em .NET 10 LTS, sem alteração de esquema.

### Revogação de Sessões Após Trocar a Senha

Um teste reproduziu que o Bearer antigo ainda conseguia consultar `/api/v1/me` após trocar a senha. O middleware agora compara a marca de segurança da sessão com a identidade atual em cada requisição autenticada, além de conferir se a conta está ativa. Cookies e Bearers antigos recebem 401 imediatamente após a alteração. Vínculo, filial e permissão continuam sendo validados separadamente.

A saída da Central renova o token CSRF e trata uma sessão já expirada como encerrada. Isso preserva **Alterar Senha → Sair → Entrar Novamente** quando o cookie anterior é invalidado. O teste do mapa foi ajustado para esperar 401, em vez de 403, nessa situação; conexões abertas continuam perdendo acesso aos eventos.

### Proxy Reverso

A API agora usa `UseForwardedHeaders` antes de HTTPS, cookies, HSTS e autenticação. `ReverseProxy:KnownProxies` aceita somente IPs explícitos. Sem configuração, nenhum cabeçalho encaminhado é aceito. Com configuração, aceita IP do cliente e protocolo, para um salto e com correspondência entre as cadeias dos dois cabeçalhos. `X-Forwarded-Host` não substitui o Host original, validado por `AllowedHosts`.

Os testes cobrem proxy autorizado/desconhecido, ausência de configuração, IPv4 mapeado em IPv6, Host forjado, cadeias inconsistentes e configurações inválidas. Referências: [ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0) e [Caddy](https://caddyserver.com/docs/caddyfile/directives/reverse_proxy).

### Conferências Adicionais

- A auditoria SQL de valores não finitos passou a verificar também `catalog_products.unit_price`, dos produtos vendidos por unidade.
- O seletor de filial do Financeiro recebeu um nome acessível explícito. Novos cenários de navegador verificam período personalizado, filial, saldo histórico, celular e negação de acesso ao entregador.
- A auditoria npm completa, incluindo ferramentas de desenvolvimento, não apontou vulnerabilidades. Dependências Flutter conferidas sem atualizar as versões travadas.

## Banco e Recuperação

São 32 migrations, encerrando em `20261210045611_UnitLocations`, sem alterações pendentes no modelo EF. As 29 tabelas vinculadas à operação mantêm RLS habilitado e forçado, com índices iniciados pelo identificador da empresa. Nenhum índice inválido, constraint sem validação, índice idêntico ou FK sem índice de apoio foi encontrado. Os valores monetários conferidos não contêm `NaN`.

Um backup em formato custom do PostgreSQL foi restaurado em banco temporário separado. A restauração e a auditoria da cópia concluíram sem erro, com as 32 migrations e os registros operacionais preservados. Somente a cópia temporária foi removida. A base original foi apenas lida nesse ensaio.

O backup contém dados locais e fica em `work/review-2026-12-11/database.dump`, ignorado pelo Git. As auditorias ficam em `work/review-database-final.log` e `work/review-restore.log`. Não publicar o backup nem copiá-lo automaticamente para o piloto. Ao final das suítes, a consulta ao PostgreSQL confirmou a remoção dos bancos e papéis temporários usados nos testes.

## Validação

| Área | Resultado | Evidência local |
| --- | --- | --- |
| API e integração PostgreSQL | 238 cenários distintos aprovados | `work/review-backend-consolidated.json`; arquivos TRX em `work/test-results/` |
| Central no navegador | 45 cenários distintos aprovados | `work/review-browser-consolidated.json`; `work/review-web-e2e.log` e `work/review-web-e2e-followup.log` |
| Regras locais da Central | 10 testes aprovados | `work/review-web-unit-final.log` |
| Compilação Vue/TypeScript | Aprovada | `work/review-web-build-final.log` |
| Aplicativo Flutter | Análise sem apontamentos; 112 testes aprovados e três opcionais ignorados | `work/review-flutter-analyze.log` e `work/review-flutter-tests.log` |
| Android | Compilação do APK debug aprovada | `work/review-android-build.log` |
| Modelo EF | Nenhuma alteração pendente de migration | `work/review-model.log` |
| Dependências | Nenhum pacote vulnerável apontado nas auditorias NuGet e npm, incluindo desenvolvimento | `work/review-dotnet-audit-final.json` e `work/review-npm-audit-all.json` |
| Banco e recuperação | Auditorias e restauração da cópia aprovadas | `work/review-database-final.log` e `work/review-restore.log` |

As contagens são consolidadas por cenário, sem somar repetições como novos testes. Na execução completa do backend atualizado, 237 passaram e um teste ainda esperava 403 após trocar a senha; a revogação imediata agora responde 401. Ajustada essa expectativa, os oito testes de `MapRealtimeTests` passaram na repetição específica. Os dez novos cenários de proxy e revogação também passaram em execução específica.

Na primeira execução completa do navegador, 42 passaram e três falharam por preparação/sincronização dos testes: um cadastro repetia o celular de outro cenário, o teste de rota supunha que a conta teria somente uma empresa e uma espera de login terminava antes da resposta HTTP. Corrigidos esses pontos, os 18 cenários relacionados passaram juntos, incluindo os três anteriores. Os fluxos de senha, permissão, estoque, atribuição parcial, itinerário, recebimentos e financeiro estão contemplados nas suítes.

O build Vue ainda informa que o pacote do mapa é grande (aproximadamente 1,10 MB minificado, 303 kB gzip). A compilação conclui; tempo de carregamento em rede móvel deve ser observado no piloto. O APK debug foi compilado, sem nova instalação ou validação em celulares físicos nesta revisão. Os três testes Flutter ignorados dependem de integração externa opcional; não representam aprovação desses cenários.

## Próxima Etapa: VPS com Docker e Caddy

Destino informado: **servidor Linux**, domínio **onentrega.com.br**. Ainda faltam a distribuição/versão do Linux, o endereço da VPS e seu acesso para executar a publicação.

O `compose.yaml` atual inicia somente o PostgreSQL de desenvolvimento, ligado ao loopback. Ainda não é a composição de produção. Após confirmar os dados da VPS, a próxima etapa deve preparar e testar:

1. Uma instância da API servindo o build da Central; Caddy como único serviço publicado nas portas 80/443. Banco e porta da API ficam na rede interna. Os estados e canais SignalR atuais pressupõem uma instância da API.
2. Imagem ASP.NET Core 10.0.16 ou patch corrigido mais recente da mesma linha, sem root. Preservar fuso horário/globalização para `America/Sao_Paulo` e formatos brasileiros.
3. `ASPNETCORE_ENVIRONMENT=Production`, `AllowedHosts` com o domínio real e `ReverseProxy__KnownProxies__0` com o IP interno reservado ao Caddy. Não habilitar confiança irrestrita em proxies.
4. Credenciais separadas de migração e execução. A API usa `onentrega_app`, sem privilégios elevados, propriedade de tabelas, `TRUNCATE` ou bypass de RLS. Aplicar migrations com a credencial própria antes de iniciar a API; segredos fora da imagem e do repositório.
5. Volumes persistentes para PostgreSQL, certificados do Caddy e Data Protection (`DataProtection__KeyPath`), com permissões restritas. Backup periódico protegido, cópia fora da VPS e ensaio de recuperação na hospedagem.
6. Validar login/logout, CSRF, cookies seguros, WebSocket, revogação e mapas pelo domínio HTTPS real. Conferir logs e reinícios. `/health/live` indica processo ativo, sem comprovar sozinho a disponibilidade do banco.
7. Compilar o app para a origem HTTPS definitiva e configurar assinatura Android de distribuição, preservando sua chave. O APK local é debug; a variante release ainda não tem chave de distribuição. O certificado de desenvolvimento não é usado em release.
8. Piloto com uma filial e poucos entregadores em celulares físicos: GPS/notificações em segundo plano, economia de bateria, perda/retorno de internet, fila offline, entregas parciais, carga e recebimentos. Sincronizar registros pendentes antes de trocar a origem da API em qualquer aparelho.

Nenhuma VPS foi provisionada, nenhum domínio público foi configurado e nenhum dado foi publicado nesta revisão. O ensaio de carga anterior continua documentado separadamente; resultados locais não substituem a medição na VPS.
