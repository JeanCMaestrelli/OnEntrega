import 'package:material_ui/material_ui.dart';

import 'data/models.dart';
import 'delivery_dialog.dart';
import 'order_card.dart';
import 'order_detail_card.dart';
import 'order_details_page.dart';
import 'delivery_route_page.dart';
import 'session.dart';
import 'itinerary_page.dart';

class AssignedOrdersPanel extends StatefulWidget {
  const AssignedOrdersPanel({super.key, required this.session});
  final DriverSession session;
  @override
  State<AssignedOrdersPanel> createState() => _AssignedOrdersPanelState();
}

class _AssignedOrdersPanelState extends State<AssignedOrdersPanel>
    with AutomaticKeepAliveClientMixin {
  @override
  bool get wantKeepAlive => true;
  bool completedExpanded = false;
  bool historyRequested = false;
  DriverSession get session => widget.session;
  Future<void> refresh() async {
    await session.refreshOperation(
      ordersPage: session.visibleOperation!.ordersPage,
    );
    if (mounted && completedExpanded) {
      await session.loadCompletedOrders(
        page: session.visibleOperation?.completedPage ?? 1,
      );
    }
  }

  Future<bool?> showDelivery(DriverOrder selected) {
    final current = session.visibleOperation?.orders
        .where(
          (o) => o.dispatchId == selected.dispatchId && o.id == selected.id,
        )
        .firstOrNull;
    if (current == null || session.deliveryActionBlocker(current) != null) {
      return Future.value(false);
    }
    return showDialog<bool>(
      context: context,
      barrierDismissible: false,
      builder: (_) => DeliveryDialog(session: session, order: current),
    );
  }

  void details(DriverOrder order) => showDialog<void>(
    context: context,
    useSafeArea: false,
    barrierDismissible: false,
    builder: (_) => OrderDetailsPage(
      session: session,
      orderId: order.id,
      dispatchId: order.dispatchId,
    ),
  );
  Widget card(DriverOrder order) => Padding(
    padding: const EdgeInsets.only(bottom: 12),
    child: DriverOrderCard(
      key: ValueKey('order-${order.dispatchId}'),
      order: order,
      pendingSync: session.hasPending(order.dispatchId),
      blocker: order.dispatchStatus == 'delivered'
          ? null
          : session.deliveryActionBlocker(order),
      onDetails: session.busy ? null : () => details(order),
      onRoute:
          session.busy ||
              order.dispatchId == null ||
              order.dispatchStatus == 'delivered'
          ? null
          : () => showDeliveryRoute(
              context,
              session,
              order.id,
              order.dispatchId!,
            ),
      onDeliver: session.deliveryActionBlocker(order) != null
          ? null
          : () => showDelivery(order),
    ),
  );

  Widget section({
    required String status,
    required String title,
    required String subtitle,
    required IconData icon,
    required List<DriverOrder> rows,
    int? count,
  }) {
    final completed = status == 'delivered',
        colors = Theme.of(context).colorScheme;
    final shape = RoundedRectangleBorder(
      borderRadius: BorderRadius.circular(14),
      side: BorderSide(color: colors.outlineVariant),
    );
    return Padding(
      padding: const EdgeInsets.only(top: 12),
      child: ExpansionTile(
        key: ValueKey('order-section-$status'),
        initiallyExpanded: !completed && rows.isNotEmpty,
        enabled: !completed || (!session.busy && !session.syncing),
        shape: shape,
        collapsedShape: shape,
        clipBehavior: Clip.antiAlias,
        backgroundColor: colors.surface,
        collapsedBackgroundColor: colors.surfaceContainerLow,
        tilePadding: const EdgeInsets.symmetric(horizontal: 14, vertical: 6),
        childrenPadding: const EdgeInsets.fromLTRB(12, 8, 12, 4),
        leading: Icon(
          icon,
          color: completed ? colors.onSurfaceVariant : colors.primary,
        ),
        title: Wrap(
          spacing: 8,
          runSpacing: 5,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            Text(
              title,
              style: const TextStyle(fontSize: 15, fontWeight: FontWeight.w700),
            ),
            if (count != null)
              Container(
                padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
                decoration: BoxDecoration(
                  color: colors.secondaryContainer,
                  borderRadius: BorderRadius.circular(7),
                ),
                child: Text(
                  '$count',
                  style: TextStyle(
                    fontSize: 12,
                    fontWeight: FontWeight.w700,
                    color: colors.onSecondaryContainer,
                  ),
                ),
              ),
          ],
        ),
        subtitle: Padding(
          padding: const EdgeInsets.only(top: 4),
          child: Text(
            subtitle,
            style: const TextStyle(fontSize: 12, height: 1.4),
          ),
        ),
        onExpansionChanged: completed
            ? (expanded) {
                setState(() => completedExpanded = expanded);
                if (expanded &&
                    (!historyRequested ||
                        session.visibleOperation?.completedTotal == null ||
                        session.completedError != null)) {
                  historyRequested = true;
                  session.loadCompletedOrders(
                    page: session.visibleOperation?.completedPage ?? 1,
                  );
                }
              }
            : null,
        children: [
          if (completed && session.completedLoading)
            const Padding(
              padding: EdgeInsets.all(18),
              child: Row(
                mainAxisAlignment: MainAxisAlignment.center,
                children: [
                  SizedBox(
                    width: 18,
                    height: 18,
                    child: CircularProgressIndicator(strokeWidth: 2),
                  ),
                  SizedBox(width: 10),
                  Flexible(child: Text('Carregando concluídos…')),
                ],
              ),
            ),
          if (completed && session.completedError != null)
            Padding(
              padding: const EdgeInsets.only(bottom: 12),
              child: Column(
                children: [
                  Text(
                    session.completedError!,
                    style: TextStyle(color: colors.error, height: 1.5),
                  ),
                  TextButton.icon(
                    onPressed:
                        session.completedLoading ||
                            session.busy ||
                            session.syncing
                        ? null
                        : () => session.loadCompletedOrders(
                            page: session.visibleOperation?.completedPage ?? 1,
                          ),
                    icon: const Icon(Icons.refresh_rounded),
                    label: const Text('Tentar Novamente'),
                  ),
                ],
              ),
            ),
          if ((!completed || !session.completedLoading) &&
              rows.isEmpty &&
              (!completed || session.completedError == null))
            Padding(
              padding: const EdgeInsets.only(bottom: 16),
              child: Text(
                completed
                    ? 'Nenhuma viagem concluída neste turno.'
                    : 'Nenhuma viagem nesta situação na página atual.',
                style: TextStyle(
                  color: colors.onSurfaceVariant,
                  fontSize: 13,
                  height: 1.5,
                ),
              ),
            ),
          if (!completed || !session.completedLoading) ...rows.map(card),
          if (completed &&
              session.visibleOperation?.completedTotal != null &&
              !session.completedLoading)
            pagination(completed: true),
        ],
      ),
    );
  }

  Widget pagination({bool completed = false}) {
    final operation = session.visibleOperation!;
    final total = completed
        ? operation.completedTotal ?? 0
        : operation.ordersTotal;
    final page = completed ? operation.completedPage : operation.ordersPage;
    final pages = (total / 20).ceil().clamp(1, 2147483647);
    final description = completed
        ? (total == 1 ? 'viagem concluída' : 'viagens concluídas')
        : (total == 1 ? 'viagem ativa' : 'viagens ativas');
    final blocked = session.busy || session.syncing || session.completedLoading;
    void load(int next) {
      if (completed) {
        session.loadCompletedOrders(page: next);
      } else {
        session.refreshOperation(ordersPage: next);
      }
    }

    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 10),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text(
            '$total $description · Página $page de $pages',
            style: TextStyle(
              fontSize: 12,
              color: Theme.of(context).colorScheme.onSurfaceVariant,
            ),
          ),
          if (pages > 1)
            Row(
              mainAxisAlignment: MainAxisAlignment.spaceBetween,
              children: [
                TextButton(
                  onPressed: blocked || page <= 1 ? null : () => load(page - 1),
                  child: const Text('Anterior'),
                ),
                TextButton(
                  onPressed: blocked || page >= pages
                      ? null
                      : () => load(page + 1),
                  child: const Text('Próxima'),
                ),
              ],
            ),
        ],
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    super.build(context);
    final operation = session.visibleOperation!,
        colors = Theme.of(context).colorScheme;
    final assigned = operation.orders
        .where((o) => o.dispatchStatus == 'assigned')
        .toList();
    final delivering = operation.orders
        .where((o) => o.dispatchStatus == 'in_delivery')
        .toList();
    final completed = operation.orders
        .where((o) => o.dispatchStatus == 'delivered')
        .toList();
    return OrderDetailCard(
      key: const Key('assigned-orders-card'),
      title: 'Meus Pedidos',
      icon: Icons.assignment_outlined,
      headerActions: [
        IconButton(
          tooltip: 'Atualizar pedidos',
          onPressed: session.busy || session.syncing || session.completedLoading
              ? null
              : refresh,
          icon: const Icon(Icons.refresh_rounded),
        ),
      ],
      children: [
        if (operation.shift?.status == 'open')
          Padding(
            padding: const EdgeInsets.only(bottom: 8),
            child: OutlinedButton.icon(
              onPressed: session.busy || session.syncing
                  ? null
                  : () => showItinerary(context, session),
              icon: const Icon(Icons.route_outlined, size: 18),
              label: const Text('Meu Itinerário'),
            ),
          ),
        Text(
          'Acompanhe as viagens por situação.',
          style: TextStyle(fontSize: 12, color: colors.onSurfaceVariant),
        ),
        section(
          status: 'assigned',
          title: 'Atribuídos',
          subtitle: 'Viagens desta página aguardando início',
          icon: Icons.assignment_outlined,
          rows: assigned,
          count: assigned.length,
        ),
        section(
          status: 'in_delivery',
          title: 'Em Entrega',
          subtitle: 'Viagens desta página em andamento',
          icon: Icons.local_shipping_outlined,
          rows: delivering,
          count: delivering.length,
        ),
        pagination(),
        section(
          status: 'delivered',
          title: 'Concluídos',
          subtitle: operation.completedTotal == null
              ? 'Toque para carregar as viagens concluídas'
              : 'Viagens concluídas, inclusive entregas parciais',
          icon: Icons.task_alt_rounded,
          rows: completed,
          count: operation.completedTotal,
        ),
      ],
    );
  }
}
