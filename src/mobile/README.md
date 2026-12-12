# OnEntrega — Aplicativo dos Entregadores

## Ambiente da VPS — 12/12/2026

`config/production.json` aponta para `https://onentrega.com.br`, sem certificado local e com GPS simulado desativado. A API HTTP e a conexão SignalR usam a mesma origem. Esse arquivo contém apenas configuração pública, sem senhas ou chaves privadas.

Para executar no aparelho/emulador contra a VPS, a partir da raiz: `./scripts/run-mobile.ps1 -Environment Production -DeviceId emulator-5554`. Esse modo usa dados reais e não cria encaminhamento para localhost. O modo padrão continua sendo `Local`.

Para compilar com esse destino e assinar: `./scripts/build-mobile-production.ps1 -SigningPropertiesPath <caminho-privado>/key.properties`. A configuração é incorporada ao APK; mudar o servidor exige recompilar e reinstalar o app. A compilação de distribuição exige o arquivo privado de assinatura. Consulte [Distribuição do App Android](../../docs/distribuicao-android.md). Não distribuir a variante debug nem o release sem assinatura. Atualizações futuras devem preservar a chave de assinatura.

Base Android em Flutter 3.50.1/Dart 3.14, iniciada em 26/11/2026. Primeiro desenvolver interface e comunicação com a API no emulador; testes em celular real ficam para uma etapa posterior, antes do piloto.

## Produtos Comuns — 09/12/2026

As viagens podem conter itens em **Venda por Unidade**, além das modalidades de recipientes. O cadastro é genérico: cada pacote ou peça, como carvão embalado, gelo ou acendedor, corresponde a uma unidade inteira. O app mostra a carga e suas reservas em unidades e separa essa quantidade dos cheios/vazios no resumo de cargas mistas. Na confirmação, as quantidades continuam limitadas à viagem e à carga disponível; itens por unidade não apresentam recolhimento de vazios.

O modo `unit` identifica o item no snapshot do pedido. `productKind` acompanha os saldos e as pendências e é preservado no cache e nas projeções de entrega parcial. Caches anteriores sem esse campo continuam sendo interpretados como produtos com recipiente. Sincronização, reenvio após resposta perdida e continuação não criam recipientes para produtos comuns. Publicar API, central e APK atualizados em conjunto; clientes antigos não conhecem a apresentação da nova modalidade.

`test/standard_product_test.dart` verifica leitura/cache, resumo de carga mista, confirmação sem campos de vazios e entrega parcial offline com reinício e reenvio seguro. [Regras da central e do estoque](../../docs/pedidos.md#produtos-comuns--venda-por-unidade).

## Avisos da Operação — 09/12/2026

O sino no cabeçalho abre **Avisos da Operação**. **Ativar Avisos** solicita a permissão do Android 13 ou superior; a pessoa também pode desativar os avisos locais ou abrir as configurações do canal **Avisos da Operação**. O canal nativo usa importância alta e som padrão de notificação, respeitando o volume, o modo Não Perturbe e as preferências do Android. Permissão negada não bloqueia pedidos nem altera o indicador de conexão. Em primeiro plano, um aviso dentro do app substitui a notificação quando o Android não puder mostrá-la.

O canal SignalR autenticado do turno recebe `DriverNotice` para nova atribuição, retirada e mudança de sequência feita pela central. Reutiliza a conexão da localização; não abre um socket adicional nem acrescenta verificações ao envio periódico do GPS. O servidor publica depois do commit e revalida o destinatário, a empresa, a filial e o turno. Reenvios idempotentes e reordenações feitas pelo próprio entregador não geram outro aviso. O evento contém identificadores, tipo, número do pedido e horário; não leva nomes, endereços, credenciais ou URL de navegação.

A notificação é local, criada pelo `NotificationManager` do Android via um canal Flutter/Kotlin próprio, sem Firebase ou dependência adicional. Funciona enquanto o processo e a conexão estiverem ativos, inclusive em segundo plano. Não há entrega garantida com o app encerrado, rede suspensa pelo Android ou SignalR desconectado, nem fila/histórico de avisos. Ao reconectar, a operação é consultada novamente; isso recupera os dados atuais, sem reproduzir sons de eventos perdidos. Doze e restrições de bateria continuam sujeitos ao Android; a validação em aparelho físico permanece pendente.

O app descarta eventos de outro usuário/empresa/filial/turno, duplicados, antigos ou com formato inválido. Atualizações de pedidos recebidas juntas são agrupadas e aguardam o término de operações locais e da fila de entregas. O toque usa um token nativo de uso único e consulta a operação atual: abre a viagem ainda atribuída ou o itinerário se ela foi retirada, mudou ou está fora da página carregada. Trocar o contexto remove apenas as notificações operacionais do OnEntrega, preservando a notificação do serviço de GPS. Avisos do mesmo pedido substituem o anterior; o limite é de 20 notificações operacionais ativas.

Testes locais: `flutter test test/driver_notices_test.dart`. O cenário `integration_test/driver_notices_test.dart` usa usuários e pedidos fictícios, registra as fases `NOTICES_PERMISSION_READY`, `NOTICES_BACKGROUND_READY` e `NOTICES_TAP_READY` para o runner conceder `POST_NOTIFICATIONS` ao APK de teste, enviar HOME e tocar em **Nova Entrega** na gaveta do Android. Na execução de 09/12, o aviso chegou fora da tela, o toque abriu os detalhes atuais e a troca de contexto removeu os avisos. A captura e o log ficaram em `work/driver-notices/`, ignorados pelo Git. Depois de testes nativos, reinstalar o APK normal com `install -r` para preservar os dados e restaurar a API local.

## Localização no Mapa da Central

### Meu Itinerário — 09/12/2026

Em **Meus Pedidos**, **Meu Itinerário** abre o mapa com todas as viagens ativas do turno e paradas numeradas. O entregador pode usar as setas para alterar a sequência e **Salvar Ordem**; a central recebe a atualização por SignalR. A lista usa um endpoint próprio e inclui viagens além da página de pedidos carregada. Entregas concluídas/retiradas desaparecem e novas atribuições/continuações entram no fim. A próxima parada acompanha a ordem salva. Cada card tem um ícone de mapa; tocar no card ou no ícone abre **Rota da Entrega** para aquele pedido e viagem, sem alterar a sequência. As setas continuam dedicadas à reordenação. Se houver um rascunho de sequência, é preciso salvá-lo antes de abrir uma entrega. Viagens fora da página carregada são localizadas pelas leituras paginadas já autorizadas, somente ao abrir o card. A tela de rota oferece **Iniciar Entrega**, usando a mesma validação, persistência offline e sincronização dos pedidos. Google Maps e Waze ficam somente nessa tela e recebem o destino da viagem selecionada.

A central também pode editar. Mudanças simultâneas geram aviso e exigem atualização, preservando o rascunho local. O mapa reutiliza o GPS do turno e limita recálculos a 100 m/30 segundos. Não consulta o itinerário a cada posição. Sem SignalR, consulta a lista a cada 10 segundos enquanto a tela está ativa; ao voltar/reconectar, reconcilia com o servidor. Falhas temporárias mantêm o percurso anterior; perda de acesso limpa os dados. Sem conexão, mostra a última sequência em memória, sem salvar reordenações offline. Entregas pendentes de sincronização bloqueiam alteração/recalculo para não guiar por um plano antigo.

O percurso completo aceita até 50 paradas com destino marcado. Carga pendente permanece indicada e não é removida pela mudança da ordem. A sequência não altera a prioridade das reservas de carga nem otimiza automaticamente os destinos. As regras da API e da central estão em [Mapa da Operação](../../docs/mapa-operacao.md#itinerário-com-várias-paradas--09122026).

O cartão **Turno Operacional** oferece **Ativar GPS** durante o turno. O app solicita leituras a cada 2 segundos e envia as novas posições por SignalR; se o canal estiver indisponível, usa HTTP com intervalo mínimo de 10 segundos. A captura usa um serviço Android de localização com notificação. A troca de contexto ou saída da conta interrompe a captura. Veja permissões, limitações e configuração em [Mapa da Operação](../../docs/mapa-operacao.md).

O seletor de veículo e o turno aberto exibem o ícone conforme o tipo cadastrado: moto, caminhonete com caçamba ou veículo genérico. `GET /shifts/vehicles` inclui `type`; as respostas de turno incluem `vehicleType`, consultado no cadastro do veículo da empresa. O cache offline conserva esse campo; dados antigos sem tipo usam a representação genérica até atualizar a operação.

## Conexão e Recuperação

O indicador mostra **Conectado**, **Sem conexão** ou **Sincronizando**, com texto e ícones distintos. Enquanto o app está em primeiro plano e há uma pessoa autenticada, verifica a comunicação em intervalos de 30 segundos, reutilizando consultas recentes. Ao voltar ao app, verifica novamente. Sem registros para enviar, usa somente `GET /health/live`, sem autenticação, cookies, consulta ao banco ou recarga de pedidos; confirma a resposta esperada da API. Esse sinal indica comunicação com a central, sem substituir a validação de acesso e das operações.

Consultas que falham preservam os dados carregados. Falhas de rede, TLS, timeout, resposta inválida e HTTP 5xx atualizam o indicador; respostas de permissão, validação, conflito ou limite de tentativas mantêm a mensagem específica e não são tratadas como falta de conexão. Há um limite de 8 segundos para a checagem e de 25 segundos para cada requisição completa, incluindo a leitura da resposta. Requisições que ultrapassam esse limite são abortadas; o identificador estável da entrega permite reenviar uma operação cuja resposta foi perdida.

Com registros pendentes, a tentativa de sincronização substitui a checagem leve. Somente uma sincronização ocorre por vez; os controles de atualização ficam indisponíveis durante esse envio. Falhas temporárias mantêm a fila para nova tentativa; conflitos e revogações continuam preservados para conferência, sem reenvio automático. Em segundo plano não são iniciadas novas checagens nem novos envios da fila; uma requisição já iniciada pode terminar. Respostas de checagens anteriores à pausa, troca de contexto ou logout não sobrescrevem o estado atual. A verificação de conexão não carrega o histórico de pedidos concluídos.

Validação em 05/12/2026: 70 testes locais aprovados, dois cenários opcionais de API real não executados e análise Dart sem apontamentos. No emulador conectado à API local, remover temporariamente o encaminhamento de rede fez o indicador mudar automaticamente para **Sem conexão**, preservando turno, carga e pedidos. Restaurar o encaminhamento e voltar ao app recuperou **Conectado**. Nenhuma entrega ou alteração de turno foi registrada nessa conferência.

## Recorte Implementado

- Login por celular e senha usando a API .NET existente, CSRF no início do acesso e autenticação Bearer nas consultas.
- **Lembrar meu acesso** mantém os tokens no armazenamento seguro do aparelho, sem salvar a senha. Ao reabrir, confirma a identidade e os vínculos atuais na API; renova o acesso quando necessário. Sair da conta remove o acesso salvo.
- Seleção de empresa e filial com dados reais, respeitando vínculos, permissões e unidades autorizadas pelo servidor.
- Confirmação do contexto selecionado, troca de empresa/filial e saída da conta. Respostas atrasadas não restauram uma sessão encerrada nem substituem a nova empresa.
- Interface com identidade visual da central, máscara brasileira de celular, rolagem em telas pequenas, carregamento e mensagens de falha/limite de tentativas.
- Turno operacional com veículo da filial, abertura conectada, retomada após novo login e solicitação de fechamento. A central confere e encerra em **Turnos Operacionais**.

A seleção de empresa/filial não abre o turno: é necessário selecionar um veículo disponível e usar **Abrir Turno**. O banco garante somente um turno aberto ou em conferência por identidade global e por veículo. Sair da conta e trocar de empresa não liberam o turno. O estado é `open → closing → closed`; somente a confirmação por um administrador da filial libera uma nova abertura. O administrador também pode solicitar o fechamento pela central, inclusive após revogar o vínculo do entregador, sem pular a conferência. Administradores possuem permissão para operar; atendentes podem consultar e entregadores acessam apenas seu próprio turno e os veículos disponíveis da filial autorizada.

Os pedidos atribuídos pela central aparecem em **Meus Pedidos**, com consulta paginada, detalhes do endereço, contato, modalidades e instruções de recolhimento/devolução posterior. **Iniciar Entrega** e **Confirmar Entrega** registram cada viagem, inclusive sem conexão, conforme o fluxo abaixo. O mapa e o GPS estão disponíveis, inclusive envio de posição em segundo plano; a sincronização de entregas ocorre em primeiro plano e os pedidos são consultados pelos controles de atualização, sem push de novas atribuições. O encerramento do turno exige carga zerada e ausência de viagens atribuídas ou em entrega. Não mostrar métricas ou entregas simuladas como operação real.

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

**Lembrar meu acesso** vem marcado no login. A implementação usa [`flutter_secure_storage`](https://pub.dev/packages/flutter_secure_storage) para guardar somente os tokens de acesso/renovação, sua validade e a identificação mínima da conta. A senha não é persistida. O registro é separado por origem HTTPS da API; alterar o servidor não reutiliza o acesso salvo em outro ambiente. Desmarcar a opção mantém o acesso apenas em memória e remove qualquer sessão anteriormente salva.

Ao iniciar, o app consulta `/me` e usa os vínculos ativos retornados pelo servidor; permissões e filiais são novamente consultadas ao escolher a empresa. O token próximo de expirar ou rejeitado com 401 aciona `/auth/refresh`, com CSRF anônimo, sem enviar o Bearer expirado. A renovação tem uma única repetição da consulta original e atualiza os tokens no armazenamento seguro. Rejeição definitiva remove a sessão salva. Em falhas temporárias de conexão, pode recuperar a última operação previamente baixada da mesma identidade, identificando os dados locais; a autorização efetiva continua sendo validada pelo servidor na sincronização. Essa recuperação exige acesso lembrado e um turno previamente carregado; não permite um novo login ou abertura de turno offline.

**Sair da Conta** limpa a identidade e o contexto imediatamente e remove o registro persistido, incluindo quando há uma gravação/consulta anterior em andamento. Se a remoção falhar, a tela permite tentar novamente. Fechar o processo ou descartar a interface preserva o acesso lembrado; sair não encerra o turno operacional. A saída local não revoga um Bearer já copiado. A API revalida identidade, marca de segurança e vínculo em cada consulta protegida; trocar a senha invalida imediatamente os Bearers e cookies antigos, exigindo novo login.

`run-mobile.ps1` exporta somente o certificado público local para `work/mobile-local.json`. Não envia PFX, chave privada ou senha do certificado ao aplicativo. O cliente de desenvolvimento confia nesse certificado específico, mantendo a validação de hostname; não existe callback que aceite qualquer certificado. A confiança adicional só é aplicada em debug e para `localhost`.

Em produção, fornecer `API_BASE_URL` com uma origem HTTPS e certificado válido. O certificado local não é usado em release; HTTP e redirecionamento automático estão desabilitados. Assinatura de distribuição e validação em aparelhos reais permanecem pendentes antes de publicar.

O Android está configurado com backup do aplicativo desabilitado. A variante release não usa a chave de debug; configurar a assinatura própria de distribuição antes de gerar um pacote publicável.

## Validação

Na pasta `src/mobile`:

```powershell
..\..\scripts\flutter.ps1 analyze
..\..\scripts\flutter.ps1 test
```

`access_test.dart` cobre CSRF/Bearer, escopo de filiais, descarte de resposta antiga após logout/troca de empresa, limite de autenticação, rejeição de HTTP, repetição de abertura após perda de resposta, exclusividade, fechamento pendente e navegação em tela pequena. `real_api_test.dart` é uma verificação optativa contra o banco temporário de `OnEntrega.BrowserHost --serve`, na porta 7243, usando exclusivamente as contas de teste já definidas em `AccessFixture`.

`remember_login_test.dart` cobre persistência sem senha, renovação, remoção após rejeição, falha de conexão, leitura atualizada dos vínculos, isolamento por servidor, dados corrompidos, resposta/gravação atrasada após logout, falhas no armazenamento e a opção na interface. O teste real adicional simula a expiração no cliente para validar a renovação com CSRF no backend e a continuidade do isolamento entre empresas.

Validação do acesso salvo em 28/11/2026: análise estática sem avisos e 31 testes aprovados, incluindo dois contra a API real em banco descartável. No emulador Android API 37, login com a conta fictícia, encerramento forçado do processo e reabertura recuperaram o acesso sem digitar credenciais. Após **Sair da Conta** e novo reinício, os campos permaneceram vazios e a conta não foi recuperada. O app foi então recompilado para a API local de desenvolvimento.

Validação em 26/11/2026: análise estática sem avisos, 12 testes de acesso/interface aprovados e um teste adicional contra a API .NET real, incluindo abertura, fechamento pendente, retomada após novo login e negação entre empresas. A suíte do backend passou com 120 testes e a central com 31 testes de navegador. APK debug compilado e instalado no emulador Android 17/API 37; login real e recuperação do turno em conferência também foram conferidos no Android usando exclusivamente contas de banco temporário. O aplicativo foi restaurado para a API local com os campos de acesso limpos. O banco e o papel temporários foram removidos após os testes. GPS, segundo plano, persistência offline e aparelhos reais não foram validados nesta etapa.

Para o teste real, passar `--dart-define-from-file` apontando a um JSON local com `API_BASE_URL=https://localhost:7243`, `DEV_CA_BASE64` contendo o certificado público PEM codificado em base64 e `TEST_REAL_API=true`. O host exige as variáveis de teste descritas em `scripts/test-web.ps1`; deve ser encerrado com Enter ao terminar para remover seu banco/papel temporários. Nunca executar esse teste apontando para dados operacionais de uma empresa.

Para incluir os turnos no teste real, iniciar o host com `--serve --mobile-shifts` e acrescentar `TEST_REAL_SHIFTS=true` ao JSON local. Essa opção cadastra somente dois veículos de teste no banco descartável do host. Não adiciona dados ao banco de desenvolvimento.

## Minha Carga

O card **Turno Operacional** é expansível. Com pedidos disponíveis, inicia recolhido com situação, veículo e totais em posse; a seta **Expandir Turno** abre o detalhamento de carga e as ações de atualização/fechamento. Sem pedidos, o detalhamento inicia aberto. Recolher não altera o turno nem os dados da operação.

O painel do turno exibe cheios e vazios por produto, consultados em `GET /tenants/{empresa}/shifts/{turno}/cargo`. **Atualizar Carga** recarrega a operação e os saldos reais. A carga é registrada na central, pela filial de origem, com carregamento, reposição e devolução à base. O aplicativo mantém a última consulta durante a solicitação de fechamento; a central só pode encerrar quando a carga estiver zerada. Falhas de atualização são informadas e não presumem saldo zero.

Cheios e vazios reservados para pedidos aparecem separados das quantidades em posse. A consulta à API exige que a empresa e filial selecionadas correspondam ao turno ativo; escolher outra filial não traz os dados operacionais do turno anterior. Confirmações pendentes projetam a carga local até a sincronização. A central registra transferências entre veículos da mesma filial, inclusive reposição da caminhonete para a moto e retorno dos vazios. Coleta avulsa de recipientes na rua permanece pendente.

## Viagens e Pendência de Carga — 28/11/2026

Em **Meus Pedidos**, cards retangulares separam **A Entregar** e **Viagens Concluídas**, com cliente, número/viagem e ações explícitas. A próxima viagem de um pedido parcialmente entregue mostra **Continuação Pendente** e o botão **Iniciar Continuação**, que abre a confirmação antes de registrar o início. A **Pendência de Entrega** informa o progresso do pedido e os produtos restantes; continua visível mesmo após reabastecer. **Pendência de Carga** é um aviso separado, referente à carga desta viagem.

O progresso vem da API em `deliveryProgress`, agregando as entregas confirmadas de todas as viagens do pedido, inclusive de outros entregadores, sem expor as viagens ou identidades deles. Os totais são calculados antes da paginação. Cache, reinício offline e projeções locais preservam esse progresso. Uma confirmação parcial não informa que o pedido inteiro foi concluído.

Nos detalhes, **Previsto para a Viagem** mostra as quantidades programadas e **Entregue de Fato** mostra as confirmações e os vazios recolhidos, por item. **Não Entregue Nesta Viagem** conserva o saldo histórico daquela viagem; a pendência atual continua no progresso geral. Os resultados vêm de `dispatches[].outcome` e também são preservados nas confirmações/cache offline. Cache antigo sem resultados não é interpretado como entrega de quantidade zero; atualizar os pedidos recupera as confirmações da API.

Os detalhes do pedido abrem em tela cheia, respeitando as áreas do sistema. Cabeçalho, total geral e ações ficam fixos; somente o conteúdo central rola. **Cliente e Entrega** agrupa nome, celular e endereço, e **Pagamento** separa as condições dos valores efetivamente entregues/recebidos. O total geral continua sendo uma referência do pedido inteiro. O fechamento manual usa X ou **Cancelar**, bloqueados durante a gravação. A interface acomoda fonte ampliada e orientação horizontal sem esconder as ações.

**Meus Pedidos** identifica cada viagem programada, inclusive quando o mesmo pedido possui duas viagens do entregador. A API retorna somente os itens e instruções daquela viagem, preservando o total geral do pedido como referência. Esse total não representa uma cobrança adicional a cada viagem. A fila não expõe as viagens de outro entregador.

Uma viagem pode ser atribuída e iniciada com carga insuficiente. O pedido passa para **Em Entrega** ao aceitar. Nos cards, o chip **Pendência de Carga** acompanha a situação, e **Pendência de Carga** aparece em um card antes de **Nesta Viagem**. **Confirmar Entrega** fica desabilitado na lista e nos detalhes enquanto houver pendência de carga da viagem. Após a reposição, **Atualizar Carga** consulta as reservas e libera a confirmação quando não houver falta. A confirmação já aberta também revalida esse bloqueio. Na confirmação, informe apenas as quantidades efetivamente entregues; o restante permanece pendente para outra viagem. Pelo menos uma unidade deve ser entregue; quantidades acima da carga física ou reservadas para viagens anteriores são recusadas.

Uma confirmação parcial encerra o registro daquela viagem e prepara automaticamente outra para o mesmo entregador com o saldo, no turno aberto. A central pode retirar a atribuição da próxima viagem para redistribuir as quantidades a outros entregadores da mesma filial. O pedido só fica **Entregue** quando todas as quantidades originais estiverem confirmadas. Se o turno já estiver em conferência, o saldo fica livre para redistribuição pela central.

**Atualizar Carga** consulta a operação sem fechar os detalhes. Reposições pela base ou entre veículos recalculam a pendência. Falhas definitivas de sincronização continuam explicadas junto ao botão, com **Sincronizar Registros** para nova tentativa; nenhum registro pendente é apagado. Se a viagem deixar de estar disponível, os detalhes antigos deixam de permitir ações.

## Mapa e Rota da Entrega — 09/12/2026

Os pedidos ativos oferecem **Ver Rota** no card e nos detalhes. A tela mostra o ponto confirmado para o pedido, a posição do próprio entregador, o percurso pelas ruas e os totais estimados de distância e tempo. **Ver Rota Completa** enquadra o percurso; **Acompanhar Minha Posição** acompanha o GPS. O marcador conserva o padrão do veículo, inclusive moto e caminhonete.

O mapa usa MapLibre Native com o mesmo estilo OpenFreeMap da central. Reutiliza a captura de GPS do turno, sem abrir uma segunda assinatura ou alterar os intervalos do SignalR e da contingência. O percurso é calculado pelo backend usando o Geoapify, com o perfil do veículo, e pode ser recalculado manualmente. Com o mapa visível, deslocamentos de pelo menos 100 m podem gerar outro cálculo, respeitando 30 segundos entre tentativas. A estimativa não inclui trânsito em tempo real.

O endpoint `POST /tenants/{tenantId}/orders/{orderId}/dispatches/{dispatchId}/route` exige `shifts.operate`, viagem ativa do próprio usuário, acesso à empresa/filial e turno elegível. O app não informa identificadores de outro entregador ou coordenadas para calcular uma rota arbitrária; o servidor resolve os pontos já salvos. A chave Geoapify permanece no backend. As permissões da central não foram concedidas ao entregador.

O destino é preservado no cache seguro dos pedidos, inclusive nas continuações de entregas parciais. Cadastros antigos sem ponto mostram a orientação de solicitar a marcação à central. Durante uma falha transitória, a última rota desta tela permanece visível com aviso e horário do cálculo; novas tentativas automáticas param até a tentativa manual. Sair da conta, mudar contexto, finalizar ou retirar a viagem impede reutilizar uma resposta atrasada. O mapa base e um novo cálculo dependem de conexão; não há download de mapas nem navegação offline garantida.

**Google Maps** e **Waze** abrem a orientação por voz no aplicativo instalado ou no navegador. Somente o destino é incluído no link, sem nome, telefone, identificadores ou chave da API. A navegação externa usa suas próprias configurações e pode escolher outro trajeto. Abrir o mapa ou a navegação não inicia nem confirma a entrega. Os links seguem a documentação oficial de [Maps URLs](https://developers.google.com/maps/documentation/urls/get-started) e [Waze Deep Links](https://developers.google.com/waze/deeplinks).

`flutter test integration_test/delivery_map_test.dart -d emulator-5554` confere o mapa nativo com operação, cliente, GPS e percurso fictícios, sem consultar Geoapify nem criar registros na base operacional. Após executar esse teste, recompilar/iniciar `lib/main.dart` com a configuração local para retornar ao app normal.

Validação: 91 testes locais aprovados, dois testes opcionais de API real não executados e análise Dart sem apontamentos; 46 testes de backend de rotas/atribuição aprovados em bancos descartáveis. O teste Android nativo aprovou o carregamento do estilo, camadas e marcadores, a atualização pelo mesmo GPS, o limite de recálculo e o envio do destino ao launcher simulado. Os testes de interface cobrem telefone e paisagem, falha de abertura de navegação, cache antigo e descarte de resposta após logout.

## Teste Integrado da Operação

Na raiz do repositório, com PostgreSQL e os SDKs locais configurados, executar:

```powershell
.\scripts\test-mobile-flow.ps1
```

O script abre a API de testes em `https://localhost:7243`, cria um banco e um papel temporários e usa `DriverApi` e `DriverSession` reais do Flutter. O cenário cobre cadastro e atribuição na central, falta e reposição de carga, destino e cálculo de rota, entrega parcial com resposta perdida, reinício offline e recuperação pela checagem de conexão. Confere os saldos de carga, pagamentos e recipientes, além do bloqueio de rota após conclusão e do isolamento entre empresas.

O transporte HTTP simula somente a interrupção da conexão e a perda da resposta depois de a entrega ter sido gravada. O cálculo de percurso usa um provedor fictício exclusivo do `BrowserHost --mobile-flow`; não consulta Geoapify nem usa clientes ou posições reais. O servidor é encerrado e seu banco temporário é removido ao final, inclusive quando uma asserção falha. O teste fica desabilitado na suíte comum e só aceita a origem local de testes.

Uma atualização de dados durante o cálculo descarta a resposta antiga e permite recalcular. Ela não retira o destino nem trata a viagem válida como acesso revogado. Logout, mudança de contexto e revogação continuam impedindo a reutilização da rota.

## Confirmação de Entrega e Operação Offline — 28/11/2026

A confirmação usa tela cheia, cabeçalho e ações fixos e os mesmos cards dos detalhes. As quantidades são selecionadas por botões ou lista, sem digitação livre. A quantidade entregue fica limitada à viagem e à carga disponível, respeitando as reservas anteriores. As explicações e validações permitem quebra de linha.

**Vazios Recolhidos** permite selecionar os recipientes da entrega atual mais o saldo anterior do mesmo cliente, produto e filial, informado pela API e preservado no cache. O app mostra separadamente a origem das quantidades. A confirmação prioriza os vazios da entrega atual; o excedente baixa as pendências anteriores mais antigas e entra na carga do entregador, sem aumentar o estoque da base. O histórico da viagem mostra essas devoluções separadamente. Sem conexão, o saldo conhecido é projetado também nas outras viagens do mesmo cliente; na sincronização, a API revalida o saldo e preserva conflitos para conferência.

Nos detalhes da viagem, **Iniciar Entrega** passa de `assigned` para `in_delivery`. **Confirmar Entrega** informa quantidade entregue por item, vazios recolhidos, valor recebido em reais e forma de recebimento. As quantidades não podem exceder a viagem; pelo menos um item deve ser entregue. O valor recebido é limitado ao subtotal efetivamente entregue, sem repetir o total geral a cada viagem. Saldo não pago exige a autorização do pedido. A diferença de vazios gera pendência no histórico do cliente.

As autorizações registradas no pedido permitem ajustar o recebimento no local: um cliente autorizado pode pagar e devolver os recipientes depois, mesmo que o pedido previsse o recebimento imediato e zero recipientes adiados. A previsão original permanece preservada; a confirmação registra o que aconteceu. **Não recebido** zera o valor em reais. Informar valor positivo exige Dinheiro, Cartão ou Pix. Sem autorização, o app e a API impedem essas pendências; caches antigos sem a autorização de recipientes continuam limitados à previsão já conhecida até a próxima atualização conectada.

O servidor confirma tudo em uma transação: itens entregues, cheios/vazios da carga, movimentos imutáveis, recibo do pagamento, pendência de recipientes, próxima viagem e histórico do pedido. A entrega não movimenta novamente o estoque da base, que já foi baixado no carregamento. A continuação usa o UUID da confirmação como identificador estável; reenvios não criam viagens adicionais. O pedido permanece **Em Entrega** até que todos os itens sejam entregues, independentemente de pagamentos ou recipientes pendentes. Viagens já iniciadas não podem ser retiradas pela central.

As rotas `POST /tenants/{id}/orders/{order}/dispatches/{trip}/start` e `/complete` exigem o próprio entregador do turno, permissão operacional e acesso ativo à filial. Cada registro possui UUID estável, versão da viagem e horário do aparelho; o servidor registra separadamente seu horário de recebimento. Repetir o mesmo UUID e conteúdo recupera o resultado sem duplicar carga, pagamento ou pendência. Conteúdo diferente com o mesmo ID, versão antiga ou acesso revogado permanece pendente para conferência.

Antes de indicar sucesso no aparelho, o app grava a operação e a fila no armazenamento seguro, separados por origem HTTPS e identidade. A tela mostra **Aguardando Sincronização**, inclusive após reiniciar o processo. Somente viagens da última página carregada e do turno/filial salvos estão disponíveis offline. O app tenta enviar ao registrar, ao reabrir e a cada 30 segundos enquanto está em execução; **Sincronizar Agora** permite tentar manualmente. Não existe promessa de execução com o app encerrado. A abertura e a conferência final do turno continuam conectadas.

O saldo da próxima viagem também é preservado offline. Quando todos os pedidos do turno estão no cache, a projeção considera a carga física restante e as demandas das outras viagens. Com páginas não carregadas, a disponibilidade da continuação fica conservadora até uma atualização conectada, para não consumir reservas desconhecidas. Uma reposição precisa ser registrada pela central e consultada pelo app; informar entrega nunca cria carga.

Com registros pendentes, trocar de empresa/filial e solicitar fechamento ficam bloqueados. Sair da conta remove os tokens, preservando os registros operacionais para o próximo login da mesma identidade; outra pessoa não pode lê-los nem enviá-los. Erros de armazenamento impedem indicar que uma nova entrega foi salva. Conflitos e revogações não descartam o registro nem sobrescrevem a central silenciosamente.

Validação em 28/11/2026: 138 testes do backend aprovados, 35 testes locais do Flutter e análise estática sem avisos. Os 32 cenários da central foram validados; o cenário ampliado de entrega foi repetido após corrigir seu seletor de verificação do pagamento. No Android API 37 com API real e banco descartável, foi carregada uma viagem de dois cheios, desligado o encaminhamento à API, registrado início e conclusão e reiniciado o processo ainda offline. Os dois registros permaneceram salvos; a central continuava Atribuída e com carga intacta antes da conexão. Após sincronizar, ficou Entregue, com carga de três cheios/um vazio, R$ 240,00 entregues, R$ 100,00 recebidos e uma única pendência de recipiente. A conta fictícia foi desconectada, o banco de teste removido e o app restaurado para a API local. Backup local anterior à migração: `work/checkpoints/2026-11-28-entregas/before-migration.dump` (ignorado pelo Git).

## Marcador da Filial — 10/12/2026

**Meu Itinerário** e **Rota da Entrega** exibem um ícone de loja verde escuro, com o nome da filial acima, usando a localização confirmada em **Unidades** na central. O ponto acompanha `ShiftResponse.unitLocation` e o cache da operação, inclusive offline. Caches antigos sem esse campo continuam válidos. Sem localização cadastrada, o mapa omite a base; sem GPS do entregador, a base continua identificada corretamente.

O enquadramento completo inclui filial, destinos, GPS e percurso. A filial é uma referência visual, não uma parada adicionada ao itinerário. A projeção dos ícones continua em lote na superfície nativa, sem geocodificação ou novas consultas de autorização no fluxo de GPS.

## Pedidos por Situação — 30/11/2026

**Meus Pedidos** agrupa as viagens em **Atribuídos**, **Em Entrega** e **Concluídos**, todas expansíveis. As seções ativas com viagens começam abertas. A consulta inicial usa `status=active` e não recebe viagens concluídas. As seções ativas compartilham a página de 20 viagens, com contagens da página atual e navegação própria; o histórico tem página independente.

**Concluídos** começa fechado e consulta `status=delivered` somente na primeira expansão de cada abertura do app, com as viagens mais recentes primeiro, inclusive quando já existe histórico em cache. Recolher e reabrir reutiliza a página carregada; **Atualizar pedidos** renova o histórico somente se a seção estiver aberta. Falhas têm nova tentativa local, sem remover os pedidos ativos ou os registros aguardando sincronização. A página de concluídos já consultada fica no cache seguro; uma página ainda não consultada exige conexão.

O agrupamento considera a situação de cada viagem. Uma viagem concluída pode pertencer a um pedido parcialmente entregue; o aviso de pendência de produtos permanece no cartão. Resultados atrasados de outro turno, empresa ou filial são descartados. O cache das viagens concluídas não entra no cálculo das reservas dos pedidos ativos, e as seções mantêm seu estado ao rolar a tela.

Validação: 57 testes locais do Flutter aprovados, dois testes opcionais de API real não executados, análise estática sem avisos e teste de integração dos filtros de situação/paginação da API aprovado. Aplicativo atualizado por hot restart no emulador Android, usando a API local.
