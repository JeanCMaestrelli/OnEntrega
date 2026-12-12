# Publicação pelo GitHub e Easypanel

## Fluxo de Versões

O código fica no GitHub e a imagem no GitHub Container Registry (GHCR). A VPS somente baixa e executa a imagem; o build ocorre no GitHub Actions. O banco do piloto começa vazio, sem importar os dados locais.

- `ci.yml`: valida pushes em `master`, pull requests para `master` e execuções manuais. Usa PostgreSQL 18 descartável, testa a API, compila e testa a Central, executa os fluxos de navegador e constrói a imagem Linux sem publicá-la. As branches de trabalho são validadas pelo pull request, evitando execuções duplicadas no mesmo envio.
- `publish.yml`: uma tag `v0.1.0` ou `v0.1.0-rc.1` executa a mesma validação antes de publicar a imagem. Cada publicação possui tags de versão e commit; o resumo contém o digest exato. Não publica `latest` nem atualiza a VPS automaticamente.
- Alterações no aplicativo Flutter exigem validação e distribuição próprias. Estes workflows cobrem a API e a Central; não representam aprovação ou publicação de um APK.

As Actions estão fixadas por commit. Somente o job de publicação recebe `packages: write`, utilizando o `GITHUB_TOKEN` temporário. Nenhuma credencial da VPS, produção, Geoapify ou banco é necessária para o CI. As senhas explícitas no workflow pertencem exclusivamente ao PostgreSQL e certificado descartáveis de teste.

## Primeira Ativação

1. Sincronizar as mudanças revisadas com o histórico atual de `master`, sem reintroduzir configurações privadas ou reescrever o histórico remoto.
2. Executar e aprovar o CI no GitHub antes de criar a primeira tag. O pipeline remoto só fica ativo após os arquivos serem enviados ao repositório.
3. Criar a versão, aguardar a publicação e conferir o pacote no GitHub. Manter a imagem privada; não alterar sua visibilidade para resolver problemas de autenticação.
4. Fornecer ao Easypanel uma credencial de leitura de pacotes, sem permissão de escrita e sem acesso desnecessário a outros repositórios. Não salvar o token no código, em comandos públicos ou em logs.
5. Criar o projeto OnEntrega e configurar um serviço App com origem Docker Image usando o digest informado pelo workflow, no formato `ghcr.io/jeancmaestrelli/onentrega@sha256:...`.

## Configuração de Produção

- Uma única réplica da API serve também a Central compilada. O estado SignalR atual pressupõe uma instância.
- Container executado pelo usuário `app`, porta interna `8080`; usar Domains/Traefik para HTTPS, sem publicar a porta da API diretamente.
- `AllowedHosts` deve listar somente os nomes usados pelo sistema. `ReverseProxy__KnownProxies__0` deve ser o IP interno real do Traefik, conferido na rede Docker; não confiar em todos os proxies ou clientes. Revalidar após recriar o proxy.
- `ConnectionStrings__Database` usa `onentrega_app`, sem privilégios elevados, propriedade de tabelas, TRUNCATE ou bypass de RLS. A credencial de migração é separada e não permanece no container da API.
- `DataProtection__KeyPath=/data/keys` deve estar em volume persistente gravável pelo UID `1654` do usuário `app`. Não publicar sem confirmar a persistência das chaves e suas permissões.
- PostgreSQL permanece na rede privada, sem porta externa. Preservar o volume do banco. Em PostgreSQL 18, conferir o destino `/var/lib/postgresql` do volume, em vez de assumir o caminho das versões anteriores.
- Chaves de mapa e senhas são configurações de execução, fora da imagem. O contexto Docker usa uma lista de inclusão e exclui arquivos de segredos, caches, builds locais e dados de execução.

## Atualização Controlada

1. Registrar digest e versão em execução. Executar backup do banco, copiar para fora da VPS e conferir a possibilidade de restaurar.
2. Baixar o artefato `release-vX.Y.Z` no GitHub. Ele contém `migrations.sql` e `image.txt`, obtidos da mesma imagem publicada. O SQL é idempotente, mas precisa ser revisado antes de executar.
3. Aplicar migrations com a credencial própria, em janela de manutenção quando necessário. A API não aplica migrations automaticamente ao iniciar.
4. Trocar a imagem no Easypanel pelo digest aprovado e publicar. Preservar volumes, segredos, domínio e rede.
5. Conferir logs, `/health/live`, login, cookies seguros, CSRF, isolamento entre empresas, mapas e SignalR pelo domínio HTTPS. O health check sozinho não comprova a disponibilidade do banco.
6. Se houver problema de aplicação e o esquema for compatível, voltar ao digest anterior. Retornar a imagem não desfaz migrations; recuperação do banco exige procedimento separado.

Não mover uma tag de versão já publicada para outro commit. Preferir uma nova versão para cada correção e registrar o digest efetivamente implantado. Configurar proteção de `master` e das tags após verificar os recursos disponíveis no plano do repositório.

## Estado da Preparação

Os arquivos locais preparam CI e publicação de imagens; credencial GHCR no Easypanel, execução remota e primeira publicação precisam ser confirmadas separadamente. Backup externo, primeiro administrador de produção e validação em celulares reais continuam necessários antes do piloto.
