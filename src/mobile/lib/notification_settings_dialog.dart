import 'dart:async';

import 'package:material_ui/material_ui.dart';

import 'driver_notices.dart';

Future<void> showNotificationSettings(
  BuildContext context,
  DriverNotices notices,
) async {
  unawaited(notices.refreshStatus());
  await showDialog<void>(
    context: context,
    barrierDismissible: false,
    builder: (_) => NotificationSettingsDialog(notices: notices),
  );
}

class NotificationSettingsDialog extends StatelessWidget {
  const NotificationSettingsDialog({super.key, required this.notices});
  final DriverNotices notices;
  @override
  Widget build(BuildContext context) => ListenableBuilder(
    listenable: notices,
    builder: (context, _) {
      final colors = Theme.of(context).colorScheme;
      final status = notices.status;
      void close() => Navigator.of(context).pop();
      final message = !status.supported
          ? 'Avisos do Android indisponíveis neste aparelho.'
          : !status.enabled
          ? 'Avisos desativados neste aparelho.'
          : !status.allowed
          ? 'Permita as notificações do OnEntrega no Android.'
          : !status.channelAllowed
          ? 'O canal Avisos da Operação está bloqueado no Android.'
          : 'Avisos ativados. O som segue as configurações do Android.';
      return PopScope(
        canPop: false,
        child: Dialog(
          backgroundColor: colors.surface,
          insetPadding: const EdgeInsets.all(20),
          shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(16),
          ),
          clipBehavior: Clip.antiAlias,
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 480),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                Padding(
                  padding: const EdgeInsets.all(20),
                  child: Row(
                    children: [
                      Container(
                        padding: const EdgeInsets.all(10),
                        decoration: BoxDecoration(
                          color: colors.primary.withValues(alpha: .08),
                          borderRadius: BorderRadius.circular(12),
                        ),
                        child: Icon(
                          Icons.notifications_outlined,
                          color: colors.primary,
                        ),
                      ),
                      const SizedBox(width: 12),
                      const Expanded(
                        child: Text(
                          'Avisos da Operação',
                          style: TextStyle(
                            fontSize: 18,
                            fontWeight: FontWeight.w700,
                          ),
                        ),
                      ),
                      IconButton(
                        tooltip: 'Fechar',
                        onPressed: notices.busy ? null : close,
                        icon: const Icon(Icons.close),
                      ),
                    ],
                  ),
                ),
                Divider(height: 1, color: colors.outlineVariant),
                Flexible(
                  child: SingleChildScrollView(
                    padding: const EdgeInsets.all(20),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        Text(
                          message,
                          style: const TextStyle(
                            fontWeight: FontWeight.w600,
                            height: 1.5,
                          ),
                        ),
                        const SizedBox(height: 16),
                        const Text(
                          'Receba avisos de novas atribuições, retiradas e mudanças na sequência das entregas.',
                          style: TextStyle(height: 1.5),
                        ),
                        const SizedBox(height: 12),
                        const Text(
                          'Os avisos chegam enquanto o app estiver em execução e conectado, inclusive em segundo plano. Se o Android encerrar ou suspender o app, atualize suas entregas ao retornar.',
                          style: TextStyle(height: 1.5),
                        ),
                        if (notices.error != null) ...[
                          const SizedBox(height: 12),
                          Text(
                            notices.error!,
                            style: TextStyle(color: colors.error, height: 1.5),
                          ),
                        ],
                        const SizedBox(height: 20),
                        FilledButton.icon(
                          onPressed: notices.busy || !status.supported
                              ? null
                              : status.canNotify
                              ? notices.disable
                              : notices.activate,
                          icon: Icon(
                            status.canNotify
                                ? Icons.notifications_off_outlined
                                : Icons.notifications_active_outlined,
                          ),
                          label: Text(
                            notices.busy
                                ? 'Aguarde…'
                                : status.canNotify
                                ? 'Desativar Avisos'
                                : 'Ativar Avisos',
                          ),
                        ),
                        const SizedBox(height: 12),
                        OutlinedButton.icon(
                          onPressed: notices.busy || !status.supported
                              ? null
                              : notices.openSettings,
                          icon: const Icon(Icons.settings_outlined),
                          label: const Text('Configurações do Android'),
                        ),
                      ],
                    ),
                  ),
                ),
                Container(
                  padding: const EdgeInsets.fromLTRB(20, 12, 20, 16),
                  decoration: BoxDecoration(
                    border: Border(
                      top: BorderSide(color: colors.outlineVariant),
                    ),
                  ),
                  child: Align(
                    alignment: Alignment.centerRight,
                    child: OutlinedButton(
                      onPressed: notices.busy ? null : close,
                      child: const Text('Cancelar'),
                    ),
                  ),
                ),
              ],
            ),
          ),
        ),
      );
    },
  );
}
