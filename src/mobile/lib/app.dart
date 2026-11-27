import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';

import 'session.dart';
import 'data/models.dart';

const forest = Color(0xFF145343);
const canvas = Color(0xFFF4F7F5);
const ink = Color(0xFF183C38);
const muted = Color(0xFF637873);

class DriverApp extends StatelessWidget {
  const DriverApp({super.key, required this.session});
  final DriverSession session;
  @override
  Widget build(BuildContext context) => MaterialApp(
    title: 'OnEntrega',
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
      builder: (context, _) => session.person == null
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

class PhoneFormatter extends TextInputFormatter {
  static String format(String value) {
    final digits = value.replaceAll(RegExp(r'\D'), '');
    final phone = digits.length > 11 ? digits.substring(0, 11) : digits;
    if (phone.isEmpty) return '';
    if (phone.length <= 2) return '($phone';
    if (phone.length <= 7) {
      return '(${phone.substring(0, 2)}) ${phone.substring(2)}';
    }
    return '(${phone.substring(0, 2)}) ${phone.substring(2, 7)}-${phone.substring(7)}';
  }

  @override
  TextEditingValue formatEditUpdate(
    TextEditingValue oldValue,
    TextEditingValue newValue,
  ) {
    final formatted = format(newValue.text);
    final before = newValue.text
        .substring(
          0,
          newValue.selection.extentOffset.clamp(0, newValue.text.length),
        )
        .replaceAll(RegExp(r'\D'), '')
        .length;
    var cursor = 0, seen = 0;
    while (cursor < formatted.length && seen < before) {
      if (RegExp(r'\d').hasMatch(formatted[cursor])) seen++;
      cursor++;
    }
    return TextEditingValue(
      text: formatted,
      selection: TextSelection.collapsed(offset: cursor),
    );
  }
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
  Future<void> _submit() async {
    if (!_form.currentState!.validate() || widget.session.busy) return;
    FocusScope.of(context).unfocus();
    await widget.session.signIn(_phone.text, _password.text);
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
                    const SizedBox(height: 26),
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
          IconButton(
            tooltip: 'Sair da Conta',
            onPressed: session.signOut,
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
                  branch != null
                      ? 'Acesso Confirmado'
                      : company == null
                      ? 'Escolha a Empresa'
                      : 'Escolha a Filial',
                  style: const TextStyle(
                    fontSize: 28,
                    fontWeight: FontWeight.w700,
                    letterSpacing: -.8,
                  ),
                ),
                const SizedBox(height: 10),
                Text(
                  branch != null
                      ? 'Você está conectado à sua central.'
                      : company == null
                      ? 'Selecione onde você vai acessar sua operação.'
                      : 'Selecione uma das filiais autorizadas em ${company.name}.',
                  style: const TextStyle(color: muted, height: 1.6),
                ),
                const SizedBox(height: 26),
                ErrorNotice(session.error),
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
                  Container(
                    padding: const EdgeInsets.all(24),
                    decoration: BoxDecoration(
                      color: forest,
                      borderRadius: BorderRadius.circular(22),
                    ),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        const Icon(
                          Icons.verified_user_outlined,
                          color: Color(0xFFC4E6D6),
                          size: 32,
                        ),
                        const SizedBox(height: 24),
                        Text(
                          company.name,
                          style: const TextStyle(
                            color: Color(0xFFC4E6D6),
                            fontSize: 12,
                          ),
                        ),
                        const SizedBox(height: 8),
                        Text(
                          branch.name,
                          style: const TextStyle(
                            color: Colors.white,
                            fontSize: 25,
                            fontWeight: FontWeight.w600,
                          ),
                        ),
                        const SizedBox(height: 12),
                        Text(
                          branch.address,
                          style: const TextStyle(
                            color: Color(0xFFD1E6DC),
                            height: 1.6,
                          ),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(height: 20),
                  AccessCard(
                    icon: Icons.person_outline_rounded,
                    title: person.name,
                    subtitle: PhoneFormatter.format(person.phone),
                  ),
                  ShiftPanel(session: session),
                  TextButton.icon(
                    onPressed: session.changeBranch,
                    icon: const Icon(Icons.storefront_outlined, size: 20),
                    label: const Text('Trocar Filial'),
                  ),
                  TextButton.icon(
                    onPressed: session.changeCompany,
                    icon: const Icon(Icons.business_outlined, size: 20),
                    label: const Text('Trocar Empresa'),
                  ),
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

class ShiftPanel extends StatefulWidget {
  const ShiftPanel({super.key, required this.session});
  final DriverSession session;
  @override
  State<ShiftPanel> createState() => _ShiftPanelState();
}

class _ShiftPanelState extends State<ShiftPanel> {
  String? selectedVehicle;
  bool confirmingClose = false;

  String date(DateTime value) {
    final local = value.toLocal();
    String pad(int n) => n.toString().padLeft(2, '0');
    return '${pad(local.day)}/${pad(local.month)}/${local.year} às ${pad(local.hour)}:${pad(local.minute)}';
  }

  @override
  Widget build(BuildContext context) {
    final session = widget.session;
    if (!session.canOperate) {
      return const EmptyAccess(
        icon: Icons.lock_outline_rounded,
        title: 'Turno Indisponível',
        description: 'Seu perfil não permite operar como entregador nesta empresa. Confira seu acesso com o responsável.',
      );
    }
    final operation = session.operation;
    final shift = operation?.shift;
    final vehicles = operation?.vehicles ?? <ShiftVehicle>[];
    final selected = vehicles.where((v) => v.id == selectedVehicle).firstOrNull;
    return Container(
      padding: const EdgeInsets.all(22),
      decoration: BoxDecoration(
        color: Colors.white,
        borderRadius: BorderRadius.circular(20),
        border: Border.all(color: const Color(0xFFDEE7E2)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              const Icon(Icons.route_outlined, color: forest),
              const SizedBox(width: 10),
              const Expanded(
                child: Text(
                  'Turno Operacional',
                  style: TextStyle(fontWeight: FontWeight.w700, fontSize: 18),
                ),
              ),
              IconButton(
                tooltip: 'Atualizar Turno',
                onPressed: session.busy ? null : session.refreshOperation,
                icon: const Icon(Icons.refresh_rounded),
              ),
            ],
          ),
          const SizedBox(height: 14),
          if (operation == null) ...[
            const Text(
              'Atualize para confirmar seu turno e os veículos disponíveis.',
              style: TextStyle(color: muted, height: 1.6),
            ),
            const SizedBox(height: 14),
            OutlinedButton(
              onPressed: session.busy ? null : session.refreshOperation,
              child: const Text('Carregar Turno'),
            ),
          ] else if (shift != null) ...[
            Text(
              shift.status == 'closing'
                  ? 'Aguardando Conferência'
                  : 'Turno Aberto',
              style: const TextStyle(
                color: forest,
                fontWeight: FontWeight.w700,
                fontSize: 17,
              ),
            ),
            const SizedBox(height: 14),
            Text(
              '${shift.vehicleName} · ${shift.vehiclePlate}',
              style: const TextStyle(fontWeight: FontWeight.w600),
            ),
            const SizedBox(height: 8),
            Text(shift.branchName),
            const SizedBox(height: 8),
            Text(
              'Aberto em ${date(shift.openedAt)}',
              style: const TextStyle(color: muted, fontSize: 12, height: 1.6),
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
                onPressed: session.busy
                    ? null
                    : () async {
                        await session.requestClose();
                        if (mounted &&
                            session.operation?.shift?.status != 'open') {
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
                onPressed: session.busy
                    ? null
                    : () => setState(() => confirmingClose = true),
                icon: const Icon(Icons.task_alt_rounded),
                label: const Text('Solicitar Fechamento'),
              ),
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
                        child: Text(
                          '${v.name} · ${v.plate}',
                          overflow: TextOverflow.ellipsis,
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
                onPressed: session.busy || selected == null
                    ? null
                    : () => session.openShift(selected),
                icon: const Icon(Icons.play_arrow_rounded),
                label: const Text('Abrir Turno'),
              ),
            ],
          ],
          const SizedBox(height: 18),
          const Text(
            'Sair da conta ou trocar de empresa não encerra um turno aberto.',
            style: TextStyle(color: muted, fontSize: 12, height: 1.6),
          ),
        ],
      ),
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
  });
  final IconData icon;
  final String title;
  final String subtitle;
  final VoidCallback? onTap;
  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.only(bottom: 14),
    child: Material(
      color: Colors.white,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(18),
        side: const BorderSide(color: Color(0xFFDEE7E2)),
      ),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: onTap,
        child: Padding(
          padding: const EdgeInsets.all(19),
          child: Row(
            children: [
              Container(
                width: 44,
                height: 44,
                decoration: BoxDecoration(
                  color: const Color(0xFFEDF5EF),
                  borderRadius: BorderRadius.circular(13),
                ),
                child: Icon(icon, color: forest, size: 23),
              ),
              const SizedBox(width: 15),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      title,
                      style: const TextStyle(
                        fontWeight: FontWeight.w600,
                        fontSize: 15,
                      ),
                    ),
                    const SizedBox(height: 5),
                    Text(
                      subtitle,
                      style: const TextStyle(
                        color: muted,
                        fontSize: 12,
                        height: 1.6,
                      ),
                    ),
                  ],
                ),
              ),
              if (onTap != null) ...[
                const SizedBox(width: 10),
                const Icon(
                  Icons.arrow_forward_rounded,
                  color: forest,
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
