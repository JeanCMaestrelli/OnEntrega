# OnEntrega — Aplicativo dos Entregadores

Base Android em Flutter 3.50.1/Dart 3.14, iniciada em 26/11/2026. Primeiro desenvolver interface e comunicação com a API no emulador; testes em celular real ficam para uma etapa posterior, antes do piloto.

## Recorte Implementado

- Login por celular e senha usando a API .NET existente, CSRF no início do acesso e autenticação Bearer nas consultas.
- Seleção de empresa e filial com dados reais, respeitando vínculos, permissões e unidades autorizadas pelo servidor.
- Confirmação do contexto selecionado, troca de empresa/filial e saída da conta. Respostas atrasadas não restauram uma sessão encerrada nem substituem a nova empresa.
- Interface com identidade visual da central, máscara brasileira de celular, rolagem em telas pequenas, carregamento e mensagens de falha/limite de tentativas.
- Turno operacional com veículo da filial, abertura conectada, retomada após novo login e solicitação de fechamento. A central confere e encerra em **Turnos Operacionais**.

A seleção de empresa/filial não abre o turno: é necessário selecionar um veículo disponível e usar **Abrir Turno**. O banco garante somente um turno aberto ou em conferência por identidade global e por veículo. Sair da conta e trocar de empresa não liberam o turno. O estado é `open → closing → closed`; somente a confirmação por um administrador da filial libera uma nova abertura. O administrador também pode solicitar o fechamento pela central, inclusive após revogar o vínculo do entregador, sem pular a conferência. Administradores possuem permissão para operar; atendentes podem consultar e entregadores acessam apenas seu próprio turno e os veículos disponíveis da filial autorizada.

Ainda não há tarefas atribuídas, carga de veículo, mapa/GPS, confirmação de entrega ou persistência/sincronização offline. A conferência atual registra a confirmação manual e observação da central; não calcula carga ou pendências de entregas. Os módulos futuros devem acrescentar essas verificações ao fechamento antes de permitir despacho de pedidos. Não mostrar métricas ou entregas simuladas como operação real.

## API de Turnos

Todas as rotas abaixo usam `/api/v1`. As rotas da empresa exigem vínculo ativo, permissões e acesso à filial; os horários são gerados no servidor.

| Rota | Uso |
| --- | --- |
| `GET /me/active-shift` | Referência do próprio turno ativo, inclusive em outra empresa; sem nomes ou dados da operação. Retorna 204 quando não existe |
| `GET /tenants/{id}/shifts/mine` | Próprio turno aberto ou em conferência nas filiais autorizadas da empresa selecionada; 204 quando ausente |
| `GET /tenants/{id}/shifts/vehicles?unitId=...` | Veículos ativos e disponíveis da filial, sem acesso ao cadastro geral da frota |
| `POST /tenants/{id}/shifts` | Abre com `operationId`, `unitId` e `vehicleId`; repetir o mesmo ID e os mesmos dados recupera a operação registrada |
| `POST /tenants/{id}/shifts/{shiftId}/close-requests` | Solicita fechamento com `expectedVersion`; permitido ao próprio entregador ou administrador autorizado |
| `GET /tenants/{id}/shifts?unitId=...` | Central consulta até 100 turnos, priorizando os ativos, nas filiais autorizadas |
| `POST /tenants/{id}/shifts/{shiftId}/confirm-close` | Administrador confirma com versão, `reconciliationConfirmed=true` e observação opcional; somente após a solicitação |

O índice parcial `ux_shift_active_driver` impede conflito global mesmo quando RLS oculta a outra empresa. Um índice independente protege o veículo. As FKs compostas mantêm as referências na mesma empresa e garantem que a identidade corresponde ao vínculo. A API valida que o veículo pertence à filial escolhida, e seu cadastro não permite transferência de filial ou inativação com turno aberto/em conferência. A abertura é serializada com alterações do veículo e do vínculo, revalidando perfil e filiais antes de salvar. Os dados do turno são colunas próprias; nomes e placa são preservados como fotografia histórica, com auditoria de abertura, solicitação e encerramento.

## Executar no Windows

Na raiz do repositório, iniciar a API e um emulador no Device Manager do Android Studio. Em outro terminal:

```powershell
.\scripts\flutter.ps1 doctor -v
.\scripts\run-mobile.ps1
```

O wrapper usa `.tools/flutter` quando disponível, ou `flutter.bat` do PATH. Usa o Android SDK configurado em `ANDROID_HOME`/`ANDROID_SDK_ROOT`, com fallback ao local padrão do Android Studio; o JDK do Studio é usado quando `JAVA_HOME` não está definido. Não altera as variáveis permanentes do Windows. Caches Pub/Gradle ficam em `work/`.

O emulador preparado nesta máquina é `Medium_Phone_API_37.0`; sua aceleração WHPX está disponível. O dispositivo padrão do script é `emulator-5554`; usar `-DeviceId` para outro dispositivo já iniciado. O script de execução local usa ADB reverse para que `https://localhost:7241` no emulador alcance a API do computador.

O template Flutter desta versão exige Android SDK Platform 36, Build-Tools 36.0.0 e NDK 28.2.13676358. Instalar pelo SDK Manager do Android Studio ou pela CLI oficial. A versão atual do wrapper `sdkmanager.bat` falhou ao repassar o pacote NDK na instalação automática; para a CLI nova, os identificadores confirmados são `ndk/28.2.13676358` e `platforms/android-36`:

```powershell
$taskAndroidSdk = Join-Path $env:USERPROFILE 'AppData\Local\Android\Sdk'
& "$taskAndroidSdk\cmdline-tools\latest\bin\android.exe" "--sdk=$taskAndroidSdk" --no-metrics sdk install ndk/28.2.13676358 platforms/android-36
```

O diagnóstico `flutter doctor` pode aprovar o SDK antes de todos os componentes usados pela primeira compilação estarem instalados. A primeira preparação baixa arquivos grandes; as próximas compilações reutilizam os caches.

Entrar com uma conta de empresa cadastrada na central; o acesso administrativo da plataforma por e-mail não é o login do aplicativo. Senhas e tokens não são preenchidos nem registrados em logs pelo código do app.

## Autenticação e HTTPS

Nesta etapa, o token permanece somente em memória. Encerrar o processo exige novo login; armazenamento seguro e renovação da sessão serão implementados junto da persistência móvel. Sair da conta limpa o estado local e o token em memória; não revoga um token Bearer já copiado. A API revalida a identidade e o vínculo em cada consulta protegida.

`run-mobile.ps1` exporta somente o certificado público local para `work/mobile-local.json`. Não envia PFX, chave privada ou senha do certificado ao aplicativo. O cliente de desenvolvimento confia nesse certificado específico, mantendo a validação de hostname; não existe callback que aceite qualquer certificado. A confiança adicional só é aplicada em debug e para `localhost`.

Em produção, fornecer `API_BASE_URL` com uma origem HTTPS e certificado válido. O certificado local não é usado em release; HTTP e redirecionamento automático estão desabilitados. Assinatura de distribuição, armazenamento seguro e validação em aparelhos reais permanecem pendentes antes de publicar.

O Android está configurado com backup do aplicativo desabilitado. A variante release não usa a chave de debug; configurar a assinatura própria de distribuição antes de gerar um pacote publicável.

## Validação

Na pasta `src/mobile`:

```powershell
..\..\scripts\flutter.ps1 analyze
..\..\scripts\flutter.ps1 test
```

`access_test.dart` cobre CSRF/Bearer, escopo de filiais, descarte de resposta antiga após logout/troca de empresa, limite de autenticação, rejeição de HTTP, repetição de abertura após perda de resposta, exclusividade, fechamento pendente e navegação em tela pequena. `real_api_test.dart` é uma verificação optativa contra o banco temporário de `OnEntrega.BrowserHost --serve`, na porta 7243, usando exclusivamente as contas de teste já definidas em `AccessFixture`.

Validação em 26/11/2026: análise estática sem avisos, 12 testes de acesso/interface aprovados e um teste adicional contra a API .NET real, incluindo abertura, fechamento pendente, retomada após novo login e negação entre empresas. A suíte do backend passou com 120 testes e a central com 31 testes de navegador. APK debug compilado e instalado no emulador Android 17/API 37; login real e recuperação do turno em conferência também foram conferidos no Android usando exclusivamente contas de banco temporário. O aplicativo foi restaurado para a API local com os campos de acesso limpos. O banco e o papel temporários foram removidos após os testes. GPS, segundo plano, persistência offline e aparelhos reais não foram validados nesta etapa.

Para o teste real, passar `--dart-define-from-file` apontando a um JSON local com `API_BASE_URL=https://localhost:7243`, `DEV_CA_BASE64` contendo o certificado público PEM codificado em base64 e `TEST_REAL_API=true`. O host exige as variáveis de teste descritas em `scripts/test-web.ps1`; deve ser encerrado com Enter ao terminar para remover seu banco/papel temporários. Nunca executar esse teste apontando para dados operacionais de uma empresa.

Para incluir os turnos no teste real, iniciar o host com `--serve --mobile-shifts` e acrescentar `TEST_REAL_SHIFTS=true` ao JSON local. Essa opção cadastra somente dois veículos de teste no banco descartável do host. Não adiciona dados ao banco de desenvolvimento.
