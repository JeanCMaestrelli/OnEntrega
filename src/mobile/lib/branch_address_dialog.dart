import 'package:material_ui/material_ui.dart';

import 'data/models.dart';
import 'order_detail_card.dart';

enum BranchDialogAction { changeBranch, changeCompany }

class BranchAddressDialog extends StatelessWidget {
  const BranchAddressDialog({
    super.key,
    required this.company,
    required this.branch,
    required this.canChangeOperation,
  });

  final Company company;
  final Branch branch;
  final bool canChangeOperation;

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    void close() => Navigator.of(context).pop();
    final buttonStyle = OutlinedButton.styleFrom(
      minimumSize: const Size.fromHeight(48),
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(12)),
    );

    return PopScope(
      canPop: false,
      child: Dialog(
        insetPadding: const EdgeInsets.all(16),
        backgroundColor: colors.surface,
        surfaceTintColor: Colors.transparent,
        clipBehavior: Clip.antiAlias,
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(16),
          side: BorderSide(color: colors.outlineVariant),
        ),
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 480),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Container(
                padding: const EdgeInsets.fromLTRB(16, 10, 8, 10),
                decoration: BoxDecoration(
                  color: Color.alphaBlend(
                    colors.primary.withValues(alpha: 0.08),
                    colors.surface,
                  ),
                  border: Border(
                    bottom: BorderSide(color: colors.outlineVariant),
                  ),
                ),
                child: Row(
                  children: [
                    Icon(
                      Icons.storefront_outlined,
                      color: colors.primary,
                      size: 22,
                    ),
                    const SizedBox(width: 10),
                    Expanded(
                      child: Semantics(
                        header: true,
                        child: Text(
                          'Endereço da Filial',
                          style: TextStyle(
                            color: colors.primary,
                            fontSize: 18,
                            fontWeight: FontWeight.w700,
                            height: 1.3,
                          ),
                        ),
                      ),
                    ),
                    IconButton(
                      tooltip: 'Fechar janela',
                      onPressed: close,
                      icon: const Icon(Icons.close_rounded),
                    ),
                  ],
                ),
              ),
              Flexible(
                child: SingleChildScrollView(
                  padding: const EdgeInsets.all(16),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      OrderDetailCard(
                        icon: Icons.business_outlined,
                        title: 'Empresa e Filial',
                        children: [
                          Text(
                            company.name,
                            style: TextStyle(
                              color: colors.onSurfaceVariant,
                              fontSize: 13,
                              height: 1.5,
                            ),
                          ),
                          const SizedBox(height: 6),
                          Text(
                            branch.name,
                            style: const TextStyle(
                              fontWeight: FontWeight.w700,
                              fontSize: 16,
                              height: 1.4,
                            ),
                          ),
                          const SizedBox(height: 16),
                          OutlinedButton.icon(
                            style: buttonStyle,
                            onPressed: canChangeOperation
                                ? () =>
                                      Navigator.of(context)
                                          .pop(BranchDialogAction.changeBranch)
                                : null,
                            icon: const Icon(
                              Icons.storefront_outlined,
                              size: 20,
                            ),
                            label: const Text('Trocar Filial'),
                          ),
                          const SizedBox(height: 8),
                          OutlinedButton.icon(
                            style: buttonStyle,
                            onPressed: canChangeOperation
                                ? () =>
                                      Navigator.of(context)
                                          .pop(BranchDialogAction.changeCompany)
                                : null,
                            icon: const Icon(Icons.business_outlined, size: 20),
                            label: const Text('Trocar Empresa'),
                          ),
                        ],
                      ),
                      const SizedBox(height: 12),
                      OrderDetailCard(
                        icon: Icons.location_on_outlined,
                        title: 'Endereço',
                        children: [
                          Text(
                            branch.address,
                            style: const TextStyle(height: 1.6),
                          ),
                        ],
                      ),
                    ],
                  ),
                ),
              ),
              Container(
                padding: const EdgeInsets.fromLTRB(16, 12, 16, 16),
                decoration: BoxDecoration(
                  border: Border(top: BorderSide(color: colors.outlineVariant)),
                ),
                child: Align(
                  alignment: Alignment.centerRight,
                  child: OutlinedButton(
                    style: OutlinedButton.styleFrom(
                      minimumSize: const Size(104, 48),
                      shape: RoundedRectangleBorder(
                        borderRadius: BorderRadius.circular(12),
                      ),
                    ),
                    onPressed: close,
                    child: const Text('Cancelar'),
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
