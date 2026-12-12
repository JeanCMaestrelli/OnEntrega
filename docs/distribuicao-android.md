# Distribuição do App Android

O app usa `src/mobile/config/production.json` para acessar `https://onentrega.com.br`. A API e o SignalR usam a mesma origem HTTPS. GPS simulado e certificado local ficam desativados na distribuição.

## Assinatura e Atualizações

A chave de distribuição e o `key.properties` ficam fora do Git e da VPS, em uma pasta privada do responsável pelo projeto. Preserve uma cópia segura dos dois arquivos: atualizações precisam manter o identificador `com.onentrega.onentrega_driver` e o mesmo certificado. Não substitua a chave a cada versão. APKs debug usam outro certificado; não são pacotes de distribuição.

No PowerShell, execute `./scripts/build-mobile-production.ps1 -SigningPropertiesPath <caminho-privado>/key.properties`. O script exige a configuração de assinatura. O Gradle recebe somente o caminho pela variável `ONENTREGA_ANDROID_KEY_PROPERTIES`, e o arquivo privado contém `storeFile`, `storePassword`, `keyAlias` e `keyPassword`. Nenhum segredo faz parte da configuração pública do app.

Antes de publicar, execute o `apksigner verify --verbose --print-certs` do Android SDK, confira o pacote/versão com `aapt dump badging`, registre o SHA-256 e teste a instalação. Incremente o número de compilação de `src/mobile/pubspec.yaml` em cada atualização. Os arquivos APK não entram no histórico Git; o código, a tag Android e o manifesto público identificam cada distribuição.

## Publicação na VPS

O serviço Easypanel `onentrega/downloads` usa a imagem construída com `deploy/mobile-download/Dockerfile`, executando como usuário sem privilégios na porta 8080. O pacote de upload contém apenas `Dockerfile`, `default.conf` e `public/` com a página renderizada, APK assinado, manifesto e hash. Nunca inclua o keystore, `key.properties`, `.env`, tokens ou arquivos de dados.

A rota HTTPS `onentrega.com.br/app/` deve apontar para esse serviço, porta 8080, removendo o prefixo `/app`. A rota principal da central e a API continuam no serviço `app`. Arquivos APK usam nomes versionados e cache imutável; a página e o manifesto não são armazenados em cache. A página deve apresentar a versão efetiva, tamanho, Android mínimo e os hashes reais.

Após cada publicação, baixe o APK pela URL pública, compare seu SHA-256 e verifique a assinatura. Validação em emulador não substitui teste de GPS, notificações e bateria em aparelho físico. O app exige uma conta operacional autorizada; o download não concede acesso às empresas.

## Release GitHub e Fonte Dockerfile

No piloto, o responsável autorizou publicar o APK na release pública `android-v0.1.0-1`. O código e o manifesto são versionados; o binário fica nos assets da release. Não tornar públicos arquivos privados para viabilizar a distribuição.

Se o upload do Easypanel falhar, `scripts/package-mobile-download.ps1` também gera `Dockerfile.inline`. Ele incorpora apenas a página, configuração Nginx e manifesto públicos e baixa o APK da release usando `ADD --checksum=sha256:...`. Cole esse conteúdo na fonte **Dockerfile** do serviço `downloads`. O build falha caso o arquivo não corresponda ao hash registrado. Não precisa de token GitHub porque o instalador foi publicado para download público.

O push de código não substitui o APK nem o serviço na VPS. A workflow Android valida análise estática e testes em tags `android-v*`; a assinatura, publicação da release e implantação ainda são etapas explícitas. No celular, a atualização é instalada pela pessoa sobre o app existente, com a mesma assinatura e uma compilação maior.
