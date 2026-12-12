import 'phone_formatter.dart';

import 'dart:async';

export 'phone_formatter.dart' show PhoneFormatter;

import 'package:material_ui/material_ui.dart';

import 'session.dart';
import 'data/models.dart';
import 'assigned_orders_panel.dart';
import 'branch_address_dialog.dart';
import 'order_detail_card.dart';
import 'vehicle_icon.dart';
import 'notification_settings_dialog.dart';
import 'order_details_page.dart';
import 'itinerary_page.dart';
export 'assigned_orders_panel.dart' show AssignedOrdersPanel;

const forest = Color(0xFF145343);
const canvas = Color(0xFFF4F7F5);
const ink = Color(0xFF183C38);
const muted = Color(0xFF637873);

class DriverApp extends StatefulWidget {
  const DriverApp({super.key, required this.session});
  final DriverSession session;
  @override
  State<DriverApp> createState() => _DriverAppState();
}

class _DriverAppState extends State<DriverApp> with WidgetsBindingObserver {
  DriverSession get session => widget.session;
  final _navigator = GlobalKey<NavigatorState>();
  final _messenger = GlobalKey<ScaffoldMessengerState>();
  bool _noticeScheduled = false, _openingNotice = false, _foreground = true;
  String? _shownNotice;
  void _noticeChanged() {
    if (!mounted || _noticeScheduled || !_foreground) return;
    final notices = session.notifications;
    if (notices == null ||
        (notices.target == null && notices.latest?.key == _shownNotice)) {
      return;
    }
    _noticeScheduled = true;
    WidgetsBinding.instance.addPostFrameCallback((_) {
      _noticeScheduled = false;
      if (!mounted || !_foreground || session.restoring) return;
      final notice = notices.latest;
      if (notice != null &&
          notice.key != _shownNotice &&
          notices.matches(notice)) {
        _shownNotice = notice.key;
        if (!notices.displayedNatively) {
          _messenger.currentState?.showSnackBar(
            SnackBar(
              content: Text(notice.body),
              action: SnackBarAction(
                label: 'Ver',
                onPressed: () => notices.open(notice),
              ),
            ),
          );
        }
      }
      if (notices.target != null &&
          !_openingNotice &&
          !session.busy &&
          !session.syncing &&
          session.commands.isEmpty) {
        unawaited(_openNotice());
      }
    });
  }

  Future<void> _openNotice() async {
    final notices = session.notifications!;
    final target = notices.takeTarget();
    if (target == null || !notices.matches(target)) return;
    _openingNotice = true;
    try {
      await session.refreshOperation();
      if (!mounted || !_foreground || !notices.matches(target)) return;
      final context = _navigator.currentContext;
      if (context == null || !context.mounted) return;
      final assigned =
          target.kind == 'assigned' &&
          session.visibleOperation?.orders.any(
                (o) =>
                    o.id == target.orderId && o.dispatchId == target.dispatchId,
              ) ==
              true;
      if (assigned) {
        unawaited(
          _navigator.currentState!.push(
            MaterialPageRoute<void>(
              builder: (_) => OrderDetailsPage(
                session: session,
                orderId: target.orderId!,
                dispatchId: target.dispatchId!,
              ),
            ),
          ),
        );
      } else {
        unawaited(showItinerary(context, session));
      }
    } finally {
      _openingNotice = false;
      _noticeChanged();
    }
  }

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    session.addListener(_noticeChanged);
    final state = WidgetsBinding.instance.lifecycleState;
    _foreground = state == null || state == AppLifecycleState.resumed;
    session.setForeground(_foreground);
    _noticeChanged();
  }

  @override
  void didUpdateWidget(DriverApp oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.session != session) {
      oldWidget.session.removeListener(_noticeChanged);
      session.addListener(_noticeChanged);
      _shownNotice = null;
      oldWidget.session.setForeground(false);
      final state = WidgetsBinding.instance.lifecycleState;
      _foreground = state == null || state == AppLifecycleState.resumed;
      session.setForeground(_foreground);
      _noticeChanged();
    }
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    _foreground = state == AppLifecycleState.resumed;
    session.setForeground(_foreground);
    if (_foreground) {
      unawaited(session.notifications?.refreshStatus());
      _noticeChanged();
    }
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    session.removeListener(_noticeChanged);
    session.setForeground(false);
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => MaterialApp(
    title: 'OnEntrega',
    navigatorKey: _navigator,
    scaffoldMessengerKey: _messenger,
    debugShowCheckedModeBanner: false,
    theme: ThemeData(
      colorScheme: ColorScheme.fromSeed(
        seedColor: forest,
        primary: forest,
        surface: Colors.white,
      ),
      scaffoldBackgroundColor: canvas,
      textTheme: ThemeData().textTheme.apply(bodyColor: ink, displayColor: ink),
      appBarTheme: const AppBarTheme(
        backgroundColor: canvas,
        foregroundColor: ink,
        centerTitle: false,
        elevation: 0,
        scrolledUnderElevation: 0,
      ),
      inputDecorationTheme: InputDecorationTheme(
        filled: true,
        fillColor: Colors.white,
        contentPadding: const EdgeInsets.symmetric(
          horizontal: 18,
          vertical: 18,
        ),
        border: OutlineInputBorder(
          borderRadius: BorderRadius.circular(14),
          borderSide: const BorderSide(color: Color(0xFFD6E2DD)),
        ),
        enabledBorder: OutlineInputBorder(
          borderRadius: BorderRadius.circular(14),
          borderSide: const BorderSide(color: Color(0xFFD6E2DD)),
        ),
        focusedBorder: OutlineInputBorder(
          borderRadius: BorderRadius.circular(14),
          borderSide: const BorderSide(color: forest, width: 1.6),
        ),
      ),
      filledButtonTheme: FilledButtonThemeData(
        style: FilledButton.styleFrom(
          minimumSize: const Size.fromHeight(54),
          shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(14),
          ),
          textStyle: const TextStyle(fontSize: 16, fontWeight: FontWeight.w600),
        ),
      ),
      textButtonTheme: TextButtonThemeData(
        style: TextButton.styleFrom(minimumSize: const Size(48, 48)),
      ),
    ),
    home: ListenableBuilder(
      listenable: session,
      builder: (context, _) => session.restoring
          ? Scaffold(
              body: SafeArea(
                child: Center(
                  child: Padding(
                    padding: const EdgeInsets.all(24),
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        const Brand(),
                        const SizedBox(height: 28),
                        const CircularProgressIndicator(),
                        const SizedBox(height: 18),
                        const Text('Recuperando seu acesso…'),
                        const SizedBox(height: 18),
                        TextButton(
                          onPressed: session.signOut,
                          child: const Text('Entrar com outra conta'),
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            )
          : session.person == null
          ? LoginPage(session: session)
          : AccessPage(session: session),
    ),
  );
}

class Brand extends StatelessWidget {
  const Brand({super.key});
  @override
  Widget build(BuildContext context) => Row(
    mainAxisSize: MainAxisSize.min,
    children: [
      Container(
        width: 36,
        height: 36,
        decoration: BoxDecoration(
          color: forest,
          borderRadius: BorderRadius.circular(11),
        ),
        child: const Icon(
          Icons.double_arrow_rounded,
          color: Colors.white,
          size: 25,
        ),
      ),
      const SizedBox(width: 10),
      const Text(
        'OnEntrega',
        style: TextStyle(
          color: ink,
          fontSize: 23,
          fontWeight: FontWeight.w700,
          letterSpacing: -.7,
        ),
      ),
    ],
  );
}

class ErrorNotice extends StatelessWidget {
  const ErrorNotice(this.message, {super.key});
  final String? message;
  @override
  Widget build(BuildContext context) => message == null
      ? const SizedBox.shrink()
      : Semantics(
          liveRegion: true,
          child: Container(
            margin: const EdgeInsets.only(bottom: 20),
            padding: const EdgeInsets.all(16),
            decoration: BoxDecoration(
              color: const Color(0xFFFFF0EE),
              borderRadius: BorderRadius.circular(14),
              border: Border.all(color: const Color(0xFFF1D0CB)),
            ),
            child: Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                const Icon(
                  Icons.error_outline_rounded,
                  color: Color(0xFFA13E34),
                  size: 20,
                ),
                const SizedBox(width: 10),
                Expanded(
                  child: Text(
                    message!,
                    style: const TextStyle(
                      color: Color(0xFF8C342D),
                      height: 1.5,
                    ),
                  ),
                ),
              ],
            ),
          ),
        );
}

class LoginPage extends StatefulWidget {
  const LoginPage({super.key, required this.session});
  final DriverSession session;
  @override
  State<LoginPage> createState() => _LoginPageState();
}

class _LoginPageState extends State<LoginPage> {
  final _form = GlobalKey<FormState>();
  final _phone = TextEditingController();
  final _password = TextEditingController();
  bool _visible = false;
  bool _remember = true;
  @override
  void initState() {
    super.initState();
    _phone.text = PhoneFormatter.format(widget.session.rememberedPhone ?? '');
  }

  Future<void> _submit() async {
    if (!_form.currentState!.validate() || widget.session.busy) return;
    FocusScope.of(context).unfocus();
    await widget.session.signIn(
      _phone.text,
      _password.text,
      remember: _remember,
    );
    if (mounted) _password.clear();
  }

  @override
  void dispose() {
    _phone.dispose();
    _password.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    body: SafeArea(
      child: SingleChildScrollView(
        padding: const EdgeInsets.all(24),
        child: Center(
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 440),
            child: Form(
              key: _form,
              child: AutofillGroup(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    const SizedBox(height: 12),
                    const Brand(),
                    const SizedBox(height: 36),
                    Container(
                      width: double.infinity,
                      padding: const EdgeInsets.all(24),
                      decoration: BoxDecoration(
                        color: forest,
                        borderRadius: BorderRadius.circular(24),
                      ),
                      child: const Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Row(
                            children: [
                              Icon(
                                Icons.local_shipping_outlined,
                                size: 20,
                                color: Color(0xFFBDDCCB),
                              ),
                              SizedBox(width: 9),
                              Flexible(
                                child: Text(
                                  'APLICATIVO DO ENTREGADOR',
                                  style: TextStyle(
                                    color: Color(0xFFBDDCCB),
                                    fontSize: 10.5,
                                    letterSpacing: 1.2,
                                    fontWeight: FontWeight.w600,
                                  ),
                                ),
                              ),
                            ],
                          ),
                          SizedBox(height: 22),
                          Text(
                            'Mais perto de\ncada entrega.',
                            style: TextStyle(
                              color: Colors.white,
                              fontSize: 32,
                              height: 1.12,
                              fontWeight: FontWeight.w600,
                              letterSpacing: -1,
                            ),
                          ),
                          SizedBox(height: 12),
                          Text(
                            'Sua operação mais ágil e eficiente.',
                            style: TextStyle(
                              color: Color(0xFFD1E6DC),
                              height: 1.5,
                            ),
                          ),
                        ],
                      ),
                    ),
                    const SizedBox(height: 30),
                    const Text(
                      'Vamos Começar',
                      style: TextStyle(
                        fontSize: 25,
                        fontWeight: FontWeight.w700,
                        letterSpacing: -.6,
                      ),
                    ),
                    const SizedBox(height: 8),
                    const Text(
                      'Entre com o acesso cadastrado pela sua empresa.',
                      style: TextStyle(color: muted, height: 1.5),
                    ),
                    const SizedBox(height: 24),
                    ErrorNotice(widget.session.error),
                    if (widget.session.removalFailed) ...[
                      OutlinedButton(
                        onPressed: widget.session.busy
                            ? null
                            : widget.session.signOut,
                        child: const Text('Remover acesso salvo'),
                      ),
                      const SizedBox(height: 20),
                    ],
                    if (widget.session.hasRememberedSession) ...[
                      OutlinedButton(
                        onPressed: widget.session.busy
                            ? null
                            : widget.session.restoreSavedAccess,
                        child: const Text('Continuar com o acesso salvo'),
                      ),
                      const SizedBox(height: 20),
                    ],
                    const FieldLabel('Celular'),
                    TextFormField(
                      key: const Key('phone'),
                      controller: _phone,
                      keyboardType: TextInputType.phone,
                      textInputAction: TextInputAction.next,
                      autofillHints: const [AutofillHints.username],
                      enabled: !widget.session.busy,
                      inputFormatters: [PhoneFormatter()],
                      decoration: const InputDecoration(
                        hintText: '(DD) 99999-9999',
                        prefixIcon: Icon(
                          Icons.phone_android_outlined,
                          size: 21,
                        ),
                      ),
                      validator: (value) =>
                          RegExp(r'^[1-9][0-9]9[0-9]{8}$').hasMatch(
                            (value ?? '').replaceAll(RegExp(r'\D'), ''),
                          )
                          ? null
                          : 'Informe um celular válido com DDD.',
                    ),
                    const SizedBox(height: 20),
                    const FieldLabel('Senha'),
                    TextFormField(
                      key: const Key('password'),
                      controller: _password,
                      obscureText: !_visible,
                      autocorrect: false,
                      enableSuggestions: false,
                      enabled: !widget.session.busy,
                      textInputAction: TextInputAction.done,
                      onFieldSubmitted: (_) => _submit(),
                      decoration: InputDecoration(
                        hintText: 'Sua senha',
                        prefixIcon: const Icon(
                          Icons.lock_outline_rounded,
                          size: 21,
                        ),
                        suffixIcon: IconButton(
                          tooltip: _visible ? 'Ocultar senha' : 'Mostrar senha',
                          onPressed: widget.session.busy
                              ? null
                              : () => setState(() => _visible = !_visible),
                          icon: Icon(
                            _visible
                                ? Icons.visibility_off_outlined
                                : Icons.visibility_outlined,
                            size: 21,
                          ),
                        ),
                      ),
                      validator: (value) => value == null || value.isEmpty
                          ? 'Informe sua senha.'
                          : null,
                    ),
                    const SizedBox(height: 14),
                    CheckboxListTile(
                      key: const Key('remember-access'),
                      value: _remember,
                      onChanged: widget.session.busy
                          ? null
                          : (value) =>
                                setState(() => _remember = value ?? false),
                      contentPadding: EdgeInsets.zero,
                      controlAffinity: ListTileControlAffinity.leading,
                      title: const Text('Lembrar meu acesso'),
                      subtitle: const Text(
                        'Mantém você conectado neste aparelho. Sua senha não é salva.',
                        style: TextStyle(
                          color: muted,
                          fontSize: 12,
                          height: 1.5,
                        ),
                      ),
                    ),
                    const SizedBox(height: 20),
                    FilledButton(
                      onPressed: widget.session.busy ? null : _submit,
                      child: widget.session.busy
                          ? const SizedBox(
                              width: 22,
                              height: 22,
                              child: CircularProgressIndicator(strokeWidth: 2),
                            )
                          : const Row(
                              mainAxisAlignment: MainAxisAlignment.center,
                              children: [
                                Text('Entrar'),
                                SizedBox(width: 10),
                                Icon(Icons.arrow_forward_rounded, size: 20),
                              ],
                            ),
                    ),
                    const SizedBox(height: 20),
                    const Center(
                      child: Text(
                        'Precisa de acesso?\nFale com o responsável da sua empresa.',
                        textAlign: TextAlign.center,
                        style: TextStyle(
                          color: muted,
                          fontSize: 12,
                          height: 1.7,
                        ),
                      ),
                    ),
                    const SizedBox(height: 30),
                    const Row(
                      mainAxisAlignment: MainAxisAlignment.center,
                      children: [
                        Icon(Icons.shield_outlined, size: 15, color: muted),
                        SizedBox(width: 7),
                        Flexible(
                          child: Text(
                            'Seu acesso é pessoal e protegido.',
                            style: TextStyle(color: muted, fontSize: 11),
                          ),
                        ),
                      ],
                    ),
                    const SizedBox(height: 12),
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
    ),
  );
}

class FieldLabel extends StatelessWidget {
  const FieldLabel(this.text, {super.key});
  final String text;
  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.only(bottom: 9),
    child: Text(
      text,
      style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w600),
    ),
  );
}

class AccessPage extends StatelessWidget {
  const AccessPage({super.key, required this.session});
  final DriverSession session;
  @override
  Widget build(BuildContext context) {
    final person = session.person!;
    final company = session.company;
    final branch = session.branch;
    return Scaffold(
      appBar: AppBar(
        title: const FittedBox(
          fit: BoxFit.scaleDown,
          alignment: Alignment.centerLeft,
          child: Brand(),
        ),
        toolbarHeight: 76,
        actions: [
          _ConnectionIndicator(
            offline: session.offline,
            syncing: session.syncing,
          ),
          if (session.notifications != null)
            IconButton(
              tooltip: 'Avisos da Operação',
              onPressed: () =>
                  showNotificationSettings(context, session.notifications!),
              icon: Icon(
                session.notifications!.status.canNotify
                    ? Icons.notifications_outlined
                    : Icons.notifications_off_outlined,
              ),
            ),
          IconButton(
            tooltip: 'Sair da Conta',
            onPressed: session.busy ? null : session.signOut,
            icon: const Icon(Icons.logout_rounded),
          ),
          const SizedBox(width: 8),
        ],
      ),
      body: SafeArea(
        top: false,
        child: Center(
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 560),
            child: ListView(
              padding: const EdgeInsets.fromLTRB(24, 20, 24, 32),
              children: [
                if (branch != null) ...[
                  Semantics(
                    header: true,
                    child: Text(
                      'Olá, ${person.name}',
                      style: const TextStyle(
                        color: ink,
                        fontSize: 24,
                        fontWeight: FontWeight.w700,
                        letterSpacing: -.6,
                        height: 1.25,
                      ),
                    ),
                  ),
                  if (person.phone.isNotEmpty) ...[
                    const SizedBox(height: 8),
                    Row(
                      children: [
                        const Icon(
                          Icons.person_outline_rounded,
                          size: 16,
                          color: muted,
                        ),
                        const SizedBox(width: 6),
                        Expanded(
                          child: Text(
                            PhoneFormatter.format(person.phone),
                            style: const TextStyle(color: muted, fontSize: 12),
                          ),
                        ),
                      ],
                    ),
                  ],
                  const SizedBox(height: 20),
                ] else ...[
                  Text(
                    'OLÁ, ${person.name}',
                    style: const TextStyle(
                      color: muted,
                      fontWeight: FontWeight.w600,
                      fontSize: 11,
                      letterSpacing: 1,
                    ),
                  ),
                  const SizedBox(height: 12),
                  Text(
                    company == null ? 'Escolha a Empresa' : 'Escolha a Filial',
                    style: const TextStyle(
                      fontSize: 28,
                      fontWeight: FontWeight.w700,
                      letterSpacing: -.8,
                    ),
                  ),
                  const SizedBox(height: 10),
                  Text(
                    company == null
                        ? 'Selecione onde você vai acessar sua operação.'
                        : 'Selecione uma das filiais autorizadas em ${company.name}.',
                    style: const TextStyle(color: muted, height: 1.6),
                  ),
                  const SizedBox(height: 26),
                ],
                ErrorNotice(session.error),
                if (session.offline ||
                    session.commands.isNotEmpty ||
                    session.syncError != null) ...[
                  Container(
                    padding: const EdgeInsets.all(16),
                    margin: const EdgeInsets.only(bottom: 18),
                    decoration: BoxDecoration(
                      color: const Color(0xFFFFFBEB),
                      borderRadius: BorderRadius.circular(14),
                    ),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        Text(
                          session.commands.isNotEmpty
                              ? '${session.commands.length} Registros Aguardando Sincronização'
                              : session.offline
                              ? 'Sem Conexão com a Central'
                              : 'Atualização Pendente',
                          style: const TextStyle(fontWeight: FontWeight.w700),
                        ),
                        const SizedBox(height: 8),
                        Text(
                          session.syncError ??
                              (session.visibleOperation?.shift != null
                                  ? 'Os dados já carregados continuam disponíveis. Os registros salvos serão enviados quando a conexão voltar.'
                                  : 'Restabeleça a conexão com a central para atualizar sua operação.'),
                          style: const TextStyle(fontSize: 12, height: 1.5),
                        ),
                        TextButton(
                          onPressed: session.syncing || session.busy
                              ? null
                              : () => session.commands.isNotEmpty
                                    ? session.syncDeliveries(retry: true)
                                    : session.branch != null &&
                                          session.canOperate
                                    ? session.refreshOperation()
                                    : session.checkConnection(force: true),
                          child: Text(
                            session.syncing
                                ? 'Sincronizando…'
                                : 'Sincronizar Agora',
                          ),
                        ),
                      ],
                    ),
                  ),
                ],
                if (session.busy)
                  const Padding(
                    padding: EdgeInsets.all(30),
                    child: Center(child: CircularProgressIndicator()),
                  ),
                if (company == null) ...[
                  if (person.companies.isEmpty)
                    const EmptyAccess(
                      icon: Icons.business_outlined,
                      title: 'Nenhuma Empresa Disponível',
                      description: 'Fale com o responsável pelo seu cadastro para conferir seu vínculo e acesso.',
                    ),
                  for (final item in person.companies)
                    AccessCard(
                      icon: Icons.business_outlined,
                      title: item.name,
                      subtitle: 'Acessar empresa',
                      onTap: session.busy
                          ? null
                          : () => session.selectCompany(item),
                    ),
                ] else if (branch == null) ...[
                  if (session.access!.branches.isEmpty)
                    const EmptyAccess(
                      icon: Icons.storefront_outlined,
                      title: 'Nenhuma Filial Disponível',
                      description: 'Confira com o responsável as filiais ativas e autorizadas para seu acesso.',
                    ),
                  for (final item in session.access!.branches)
                    AccessCard(
                      icon: Icons.storefront_outlined,
                      title: item.name,
                      subtitle: item.address,
                      onTap: () => session.selectBranch(item),
                    ),
                  TextButton.icon(
                    onPressed: session.changeCompany,
                    icon: const Icon(Icons.arrow_back_rounded, size: 18),
                    label: const Text('Trocar Empresa'),
                  ),
                ] else ...[
                  AccessCard(
                    key: const ValueKey('branch-access-card'),
                    icon: Icons.storefront_outlined,
                    title: company.name,
                    subtitle: branch.name,
                    highlighted: true,
                    compact: true,
                    onTap: () async {
                      final action = await showDialog<BranchDialogAction>(
                        context: context,
                        barrierDismissible: false,
                        builder: (_) => ListenableBuilder(
                          listenable: session,
                          builder: (_, _) => BranchAddressDialog(
                            company: company,
                            branch: branch,
                            canChangeOperation:
                                !session.busy && !session.syncing,
                          ),
                        ),
                      );
                      if (!context.mounted) return;
                      switch (action) {
                        case BranchDialogAction.changeBranch:
                          session.changeBranch();
                        case BranchDialogAction.changeCompany:
                          session.changeCompany();
                        case null:
                          break;
                      }
                    },
                  ),
                  ShiftPanel(session: session),
                  if (session.visibleOperation?.shift != null) ...[
                    const SizedBox(height: 14),
                    AssignedOrdersPanel(
                      key: ValueKey(
                        'orders-${session.visibleOperation?.shift?.id}',
                      ),
                      session: session,
                    ),
                  ],
                ],
                const SizedBox(height: 28),
                const Row(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Icon(Icons.shield_outlined, color: muted, size: 17),
                    SizedBox(width: 9),
                    Expanded(
                      child: Text(
                        'Você acessa somente as empresas e filiais autorizadas para sua conta.',
                        style: TextStyle(
                          color: muted,
                          fontSize: 12,
                          height: 1.6,
                        ),
                      ),
                    ),
                  ],
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class _ConnectionIndicator extends StatelessWidget {
  const _ConnectionIndicator({required this.offline, required this.syncing});
  final bool offline, syncing;

  @override
  Widget build(BuildContext context) {
    final label = syncing
        ? 'Sincronizando'
        : offline
        ? 'Sem conexão'
        : 'Conectado';
    final color = syncing
        ? const Color(0xFF386890)
        : offline
        ? const Color(0xFF805A10)
        : forest;
    final description = syncing
        ? 'Sincronizando com a central'
        : offline
        ? 'Sem conexão com a central'
        : 'Conectado à central';
    return Tooltip(
      key: const Key('connection-status'),
      message: description,
      child: SizedBox(
        width: 104,
        child: Column(
          mainAxisAlignment: MainAxisAlignment.center,
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(
              syncing
                  ? Icons.cloud_sync_outlined
                  : offline
                  ? Icons.cloud_off_outlined
                  : Icons.cloud_done_outlined,
              size: 22,
              color: color,
            ),
            const SizedBox(height: 3),
            Text(
              label,
              textAlign: TextAlign.center,
              style: TextStyle(
                color: color,
                fontSize: 11,
                fontWeight: FontWeight.w600,
                height: 1.15,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class ShiftPanel extends StatefulWidget {
  const ShiftPanel({super.key, required this.session});
  final DriverSession session;
  @override
  State<ShiftPanel> createState() => _ShiftPanelState();
}

class _ShiftPanelState extends State<ShiftPanel>
    with AutomaticKeepAliveClientMixin {
  @override
  bool get wantKeepAlive => true;
  String? selectedVehicle;
  bool confirmingClose = false;
  bool? expanded;

  String date(DateTime value) {
    final local = value.toLocal();
    String pad(int n) => n.toString().padLeft(2, '0');
    return '${pad(local.day)}/${pad(local.month)}/${local.year} às ${pad(local.hour)}:${pad(local.minute)}';
  }

  Widget information(
    IconData icon,
    String text, {
    bool emphasized = false,
    String? vehicleType,
  }) => Row(
    crossAxisAlignment: CrossAxisAlignment.start,
    children: [
      if (vehicleType == null)
        Icon(icon, size: 18, color: emphasized ? forest : muted)
      else
        VehicleIcon(
          type: vehicleType,
          size: 18,
          color: emphasized ? forest : muted,
        ),
      const SizedBox(width: 9),
      Expanded(
        child: Text(
          text,
          style: TextStyle(
            color: emphasized ? ink : muted,
            fontSize: emphasized ? 14 : 12,
            fontWeight: emphasized ? FontWeight.w700 : FontWeight.w400,
            height: 1.5,
          ),
        ),
      ),
    ],
  );

  @override
  Widget build(BuildContext context) {
    final session = widget.session;
    super.build(context);
    if (!session.canOperate) {
      return const EmptyAccess(
        icon: Icons.lock_outline_rounded,
        title: 'Turno Indisponível',
        description: 'Seu perfil não permite operar como entregador nesta empresa. Confira seu acesso com o responsável.',
      );
    }
    final operation = session.visibleOperation;
    final updating = session.busy || session.syncing;
    final shift = operation?.shift;
    final showDetails =
        expanded ?? (shift == null || (operation?.ordersTotal ?? 0) == 0);
    final vehicles = operation?.vehicles ?? <ShiftVehicle>[];
    final selected = vehicles.where((v) => v.id == selectedVehicle).firstOrNull;
    final outlinedStyle = OutlinedButton.styleFrom(
      minimumSize: const Size.fromHeight(48),
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(12)),
    );
    return OrderDetailCard(
      key: const Key('shift-operation-card'),
      title: 'Turno Operacional',
      icon: Icons.route_outlined,
      headerActions: [
        if (shift != null)
          IconButton(
            tooltip: showDetails ? 'Recolher Turno' : 'Expandir Turno',
            onPressed: confirmingClose || session.busy
                ? null
                : () => setState(() => expanded = !showDetails),
            icon: Icon(
              showDetails
                  ? Icons.expand_less_rounded
                  : Icons.expand_more_rounded,
            ),
          ),
        IconButton(
          tooltip: 'Atualizar Turno',
          onPressed: updating ? null : session.refreshOperation,
          icon: const Icon(Icons.refresh_rounded),
        ),
      ],
      children: [
        if (operation == null) ...[
          const Text(
            'Atualize para confirmar seu turno e os veículos disponíveis.',
            style: TextStyle(color: muted, height: 1.6),
          ),
          const SizedBox(height: 14),
          OutlinedButton(
            style: outlinedStyle,
            onPressed: updating ? null : session.refreshOperation,
            child: const Text('Carregar Turno'),
          ),
        ] else if (shift != null) ...[
          information(
            Icons.local_shipping_outlined,
            '${shift.vehicleName} · ${shift.vehiclePlate}',
            emphasized: true,
            vehicleType: shift.vehicleType,
          ),
          const SizedBox(height: 10),
          Wrap(
            spacing: 10,
            runSpacing: 8,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              Container(
                padding: const EdgeInsets.symmetric(horizontal: 9, vertical: 5),
                decoration: BoxDecoration(
                  color: shift.status == 'closing'
                      ? const Color(0xFFFFF1D2)
                      : const Color(0xFFE8F3EC),
                  borderRadius: BorderRadius.circular(6),
                ),
                child: Text(
                  shift.status == 'closing'
                      ? 'Aguardando Conferência'
                      : 'Turno Aberto',
                  style: TextStyle(
                    color: shift.status == 'closing'
                        ? const Color(0xFF805A10)
                        : forest,
                    fontSize: 11,
                    fontWeight: FontWeight.w600,
                  ),
                ),
              ),
              if (!showDetails)
                Text(
                  '${cargoSummary(operation.cargo)} em posse',
                  style: const TextStyle(
                    color: muted,
                    fontSize: 12,
                    height: 1.5,
                  ),
                ),
            ],
          ),
          if (session.location != null) ...[
            const SizedBox(height: 12),
            information(Icons.location_on_outlined, session.location!.message),
            if (!session.location!.active)
              TextButton.icon(
                onPressed: () => session.location!.start(),
                icon: const Icon(Icons.my_location_rounded),
                label: const Text('Ativar GPS'),
              ),
          ],
          if (showDetails) ...[
            const SizedBox(height: 8),
            information(Icons.storefront_outlined, shift.branchName),
            const SizedBox(height: 8),
            information(
              Icons.schedule_rounded,
              'Aberto em ${date(shift.openedAt)}',
            ),
            const SizedBox(height: 18),
            const OrderSectionTitle(
              title: 'Minha Carga',
              icon: Icons.inventory_2_outlined,
            ),
            const SizedBox(height: 8),
            if (operation.cargo.isEmpty)
              const Text(
                'Nenhum carregamento registrado. A central registra a saída da filial para seu turno.',
                style: TextStyle(color: muted, height: 1.6),
              ),
            for (final item in operation.cargo)
              Container(
                margin: const EdgeInsets.symmetric(vertical: 5),
                padding: const EdgeInsets.all(12),
                decoration: BoxDecoration(
                  color: canvas,
                  border: Border.all(color: const Color(0xFFD6E2DD)),
                  borderRadius: BorderRadius.circular(10),
                ),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      item.name,
                      style: const TextStyle(
                        fontWeight: FontWeight.w700,
                        fontSize: 13,
                        height: 1.5,
                      ),
                    ),
                    const SizedBox(height: 4),
                    Text(
                      stockQuantities(item.full, item.empty, item.productKind),
                      style: const TextStyle(
                        color: ink,
                        fontSize: 13,
                        height: 1.5,
                      ),
                    ),
                    if (item.reservedFull > 0 || item.reservedEmpty > 0)
                      Text(
                        'Reservados: ${stockQuantities(item.reservedFull, item.reservedEmpty, item.productKind)}',
                        style: const TextStyle(
                          color: muted,
                          fontSize: 12,
                          height: 1.5,
                        ),
                      ),
                  ],
                ),
              ),
            const SizedBox(height: 8),
            OutlinedButton.icon(
              style: outlinedStyle,
              onPressed: updating ? null : session.refreshOperation,
              icon: const Icon(Icons.refresh_rounded),
              label: const Text('Atualizar Carga'),
            ),
            const SizedBox(height: 18),
            if (shift.status == 'closing')
              const Text(
                'A central precisa conferir e encerrar este turno. Até lá, você e o veículo continuam vinculados a esta operação.',
                style: TextStyle(color: muted, height: 1.6),
              )
            else if (confirmingClose) ...[
              const Text(
                'Finalizar sua operação e solicitar a conferência à central?',
                style: TextStyle(height: 1.6),
              ),
              const SizedBox(height: 12),
              FilledButton(
                onPressed: updating
                    ? null
                    : () async {
                        await session.requestClose();
                        if (mounted &&
                            session.visibleOperation?.shift?.status != 'open') {
                          setState(() => confirmingClose = false);
                        }
                      },
                child: const Text('Confirmar Solicitação'),
              ),
              TextButton(
                onPressed: session.busy
                    ? null
                    : () => setState(() => confirmingClose = false),
                child: const Text('Cancelar'),
              ),
            ] else
              OutlinedButton.icon(
                style: outlinedStyle,
                onPressed: updating
                    ? null
                    : () => setState(() => confirmingClose = true),
                icon: const Icon(Icons.check_circle_outline_rounded),
                label: const Text('Solicitar Fechamento'),
              ),
          ],
        ] else if (operation.active != null) ...[
          const Text(
            'Você já possui um turno ativo em outra operação. Volte à empresa e filial desse turno para continuar ou fale com a central.',
            style: TextStyle(color: muted, height: 1.6),
          ),
        ] else ...[
          const Text(
            'Escolha o veículo desta filial para iniciar. Você terá somente um turno ativo por vez.',
            style: TextStyle(color: muted, height: 1.6),
          ),
          const SizedBox(height: 18),
          if (vehicles.isEmpty)
            const Text(
              'Nenhum veículo disponível nesta filial. Confira com a central.',
              style: TextStyle(color: muted, height: 1.6),
            )
          else ...[
            DropdownButtonFormField<String>(
              key: ValueKey(
                '${session.branch!.id}-${vehicles.map((v) => v.id).join()}',
              ),
              initialValue: selected?.id,
              isExpanded: true,
              decoration: const InputDecoration(labelText: 'Veículo'),
              items: vehicles
                  .map(
                    (v) => DropdownMenuItem(
                      value: v.id,
                      child: Row(
                        children: [
                          VehicleIcon(type: v.type, color: forest),
                          const SizedBox(width: 10),
                          Expanded(
                            child: Text(
                              '${v.name} · ${v.plate}',
                              overflow: TextOverflow.ellipsis,
                            ),
                          ),
                        ],
                      ),
                    ),
                  )
                  .toList(),
              onChanged: session.busy
                  ? null
                  : (value) => setState(() => selectedVehicle = value),
            ),
            const SizedBox(height: 18),
            FilledButton.icon(
              onPressed: updating || selected == null
                  ? null
                  : () => session.openShift(selected),
              icon: const Icon(Icons.play_arrow_rounded),
              label: const Text('Abrir Turno'),
            ),
          ],
        ],
        if (shift == null || showDetails) ...[
          const SizedBox(height: 18),
          const Text(
            'Sair da conta ou trocar de empresa não encerra um turno aberto.',
            style: TextStyle(color: muted, fontSize: 12, height: 1.6),
          ),
        ],
      ],
    );
  }
}

class AccessCard extends StatelessWidget {
  const AccessCard({
    super.key,
    required this.icon,
    required this.title,
    required this.subtitle,
    this.onTap,
    this.highlighted = false,
    this.compact = false,
  });
  final IconData icon;
  final String title;
  final String subtitle;
  final VoidCallback? onTap;
  final bool highlighted;
  final bool compact;
  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.only(bottom: 14),
    child: Material(
      color: highlighted ? forest : Colors.white,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(18),
        side: BorderSide(color: highlighted ? forest : const Color(0xFFDEE7E2)),
      ),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: onTap,
        child: Padding(
          padding: EdgeInsets.all(compact ? 14 : 19),
          child: Row(
            children: [
              Container(
                width: compact ? 40 : 44,
                height: compact ? 40 : 44,
                decoration: BoxDecoration(
                  color: highlighted
                      ? const Color(0xFF286352)
                      : const Color(0xFFEDF5EF),
                  borderRadius: BorderRadius.circular(13),
                ),
                child: Icon(
                  icon,
                  color: highlighted ? Colors.white : forest,
                  size: 23,
                ),
              ),
              const SizedBox(width: 15),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      title,
                      maxLines: compact ? 1 : null,
                      overflow: compact ? TextOverflow.ellipsis : null,
                      style: TextStyle(
                        color: highlighted ? Colors.white : ink,
                        fontWeight: FontWeight.w600,
                        fontSize: 15,
                      ),
                    ),
                    const SizedBox(height: 5),
                    Text(
                      subtitle,
                      maxLines: compact ? 1 : null,
                      overflow: compact ? TextOverflow.ellipsis : null,
                      style: TextStyle(
                        color: highlighted ? const Color(0xFFD1E6DC) : muted,
                        fontSize: 12,
                        height: 1.6,
                      ),
                    ),
                  ],
                ),
              ),
              if (onTap != null) ...[
                const SizedBox(width: 10),
                Icon(
                  Icons.arrow_forward_rounded,
                  color: highlighted ? const Color(0xFFD1E6DC) : forest,
                  size: 20,
                ),
              ],
            ],
          ),
        ),
      ),
    ),
  );
}

class EmptyAccess extends StatelessWidget {
  const EmptyAccess({
    super.key,
    required this.icon,
    required this.title,
    required this.description,
  });
  final IconData icon;
  final String title;
  final String description;
  @override
  Widget build(BuildContext context) => Container(
    padding: const EdgeInsets.all(24),
    decoration: BoxDecoration(
      color: Colors.white,
      borderRadius: BorderRadius.circular(20),
      border: Border.all(color: const Color(0xFFDEE7E2)),
    ),
    child: Column(
      children: [
        Icon(icon, color: muted, size: 32),
        const SizedBox(height: 16),
        Text(
          title,
          textAlign: TextAlign.center,
          style: const TextStyle(fontWeight: FontWeight.w600, fontSize: 17),
        ),
        const SizedBox(height: 10),
        Text(
          description,
          textAlign: TextAlign.center,
          style: const TextStyle(color: muted, height: 1.6),
        ),
      ],
    ),
  );
}
