import 'dart:convert';

import 'package:flutter_secure_storage/flutter_secure_storage.dart';

import 'models.dart';
import 'route_models.dart';

abstract interface class DeliveryStore {
  Future<Json?> read(String userId);
  Future<void> write(String userId, Json state);
}

class NoDeliveryStore implements DeliveryStore {
  const NoDeliveryStore();
  @override
  Future<Json?> read(String userId) async => null;
  @override
  Future<void> write(String userId, Json state) async {}
}

class SecureDeliveryStore implements DeliveryStore {
  SecureDeliveryStore(this.origin);
  final String origin;
  final _storage = const FlutterSecureStorage();
  String _key(String user) =>
      'onentrega.operation.v1.${Uri.encodeComponent(origin)}.$user';
  @override
  Future<Json?> read(String userId) async {
    final value = await _storage.read(key: _key(userId));
    if (value == null) return null;
    final decoded = jsonDecode(value);
    if (decoded is! Json ||
        decoded['version'] != 1 ||
        decoded['userId'] != userId) {
      throw const FormatException('Invalid operation cache.');
    }
    return decoded;
  }

  @override
  Future<void> write(String userId, Json state) =>
      _storage.write(key: _key(userId), value: jsonEncode(state));
}

class DeliveryCommand {
  DeliveryCommand(
    this.companyId,
    this.branchId,
    this.shiftId,
    this.orderId,
    this.dispatchId,
    this.kind,
    this.body, {
    this.failure,
  });
  final String companyId, branchId, shiftId, orderId, dispatchId, kind;
  final Json body;
  String? failure;
  Json toJson() => {
    'company': companyId,
    'branch': branchId,
    'shift': shiftId,
    'order': orderId,
    'dispatch': dispatchId,
    'kind': kind,
    'body': body,
    'failure': failure,
  };
  factory DeliveryCommand.fromJson(Json j) => DeliveryCommand(
    j['company'] as String,
    j['branch'] as String,
    j['shift'] as String,
    j['order'] as String,
    j['dispatch'] as String,
    j['kind'] as String,
    j['body'] as Json,
    failure: j['failure'] as String?,
  );
}

Json cachePerson(Person p) => {
  'id': p.id,
  'name': p.name,
  'phoneNumber': p.phone,
  'tenants': p.companies
      .map((c) => {'id': c.id, 'name': c.name, 'isActive': true})
      .toList(),
};
Json cacheAccess(CompanyAccess a) => {
  'tenantId': a.scope.companyId,
  'allUnits': a.scope.allBranches,
  'unitIds': a.scope.branchIds,
  'permissions': a.scope.permissions,
  'branches': a.branches
      .map((b) => {'id': b.id, 'name': b.name, 'address': b.address})
      .toList(),
};
CompanyAccess readAccess(Json j) => CompanyAccess(
  CompanyScope.fromJson(j),
  (j['branches'] as List).cast<Json>().map(Branch.fromJson).toList(),
);
Json cacheOperation(OperationAccess o) => {
  'active': o.active == null
      ? null
      : {
          'id': o.active!.id,
          'tenantId': o.active!.companyId,
          'unitId': o.active!.branchId,
        },
  'shift': o.shift == null
      ? null
      : {
          'id': o.shift!.id,
          'unitId': o.shift!.branchId,
          'unitName': o.shift!.branchName,
          'vehicleName': o.shift!.vehicleName,
          'vehiclePlate': o.shift!.vehiclePlate,
          'vehicleType': o.shift!.vehicleType,
          'unitLocation': o.shift!.branchLocation?.toJson(),
          'status': o.shift!.status,
          'openedAt': o.shift!.openedAt.toUtc().toIso8601String(),
          'version': o.shift!.version,
        },
  'cargo': o.cargo
      .map(
        (c) => {
          'productId': c.productId,
          'name': c.name,
          'fullQuantity': c.full,
          'emptyQuantity': c.empty,
          'reservedFull': c.reservedFull,
          'reservedEmpty': c.reservedEmpty,
          'productKind': c.productKind,
        },
      )
      .toList(),
  'total': o.ordersTotal,
  'page': o.ordersPage,
  'activeOrdersOnly': o.activeOrdersOnly,
  'completedTotal': o.completedTotal,
  'completedPage': o.completedPage,
  'orders': o.orders
      .map(
        (r) => {
          'id': r.id,
          'number': r.number,
          'customer': r.customer,
          'phone': r.phone,
          'address': r.address,
          'payment': r.payment,
          'total': r.total,
          'items': r.items,
          'notes': r.notes,
          'destination': r.destination?.toJson(),
          'dispatch': r.dispatchId,
          'trip': r.dispatchNumber,
          'status': r.dispatchStatus,
          'version': r.dispatchVersion,
          'credit': r.allowPayLater,
          'containerReturns': r.allowContainerReturnLater,
          'customerId': r.customerId,
          'containerReturnBalances': r.containerReturnBalances,
          'collectedContainerReturns': r.containerReturns
              .map((r) => r.toJson())
              .toList(),
          'delivered': r.deliveredCents,
          'paid': r.paidCents,
          'outcomes': r.outcomes.map((i) => i.toJson()).toList(),
          'deliveryProgress': r.deliveryProgress?.toJson(),
          'pending': r.pendingCargo
              .map(
                (p) => {
                  'productId': p.productId,
                  'productName': p.productName,
                  'missingFull': p.full,
                  'missingEmpty': p.empty,
                  'productKind': p.productKind,
                },
              )
              .toList(),
          'lines': r.lines
              .map(
                (i) => {
                  'id': i.id,
                  'productId': i.productId,
                  'productName': i.name,
                  'mode': i.mode,
                  'quantity': i.quantity,
                  'deferredContainerQuantity': i.deferred,
                  'unitPrice': i.unitCents / 100,
                },
              )
              .toList(),
        },
      )
      .toList(),
};
OperationAccess readOperation(Json j) => OperationAccess(
  j['active'] == null ? null : ActiveShift.fromJson(j['active'] as Json),
  j['shift'] == null ? null : OperationalShift.fromJson(j['shift'] as Json),
  [],
  cargo: (j['cargo'] as List).cast<Json>().map(CargoBalance.fromJson).toList(),
  ordersTotal: j['total'] as int,
  ordersPage: j['page'] as int,
  activeOrdersOnly: j['activeOrdersOnly'] == true,
  completedTotal: j['completedTotal'] as int?,
  completedPage: j['completedPage'] as int? ?? 1,
  orders: (j['orders'] as List)
      .cast<Json>()
      .map(
        (r) => DriverOrder(
          r['id'] as String,
          r['number'] as int,
          r['customer'] as String,
          r['phone'] as String,
          r['address'] as String,
          r['payment'] as String,
          (r['total'] as num).toDouble(),
          (r['items'] as List).cast<String>(),
          r['notes'] as String?,
          destination: r['destination'] == null
              ? null
              : DeliveryDestination.fromJson(r['destination'] as Json),
          dispatchId: r['dispatch'] as String?,
          dispatchNumber: r['trip'] as int?,
          dispatchStatus: r['status'] as String,
          dispatchVersion: r['version'] as int,
          allowPayLater: r['credit'] == true,
          allowContainerReturnLater: r['containerReturns'] as bool?,
          customerId: r['customerId'] as String?,
          containerReturnBalances: (r['containerReturnBalances'] as Json? ?? {})
              .map((k, v) => MapEntry(k, v as int)),
          containerReturns: (r['collectedContainerReturns'] as List? ?? [])
              .cast<Json>()
              .map(CollectedContainerReturn.fromJson)
              .toList(),
          deliveredCents: r['delivered'] as int,
          paidCents: r['paid'] as int,
          outcomes: ((r['outcomes'] as List?) ?? [])
              .cast<Json>()
              .map(DeliveryOutcome.fromJson)
              .toList(),
          deliveryProgress: r['deliveryProgress'] == null
              ? null
              : OrderDeliveryProgress.fromJson(r['deliveryProgress'] as Json),
          pendingCargo: (r['pending'] as List)
              .cast<Json>()
              .map(OrderCargoPending.fromJson)
              .toList(),
          lines: (r['lines'] as List)
              .cast<Json>()
              .map(DeliveryLine.fromJson)
              .toList(),
        ),
      )
      .toList(),
);

OperationAccess projectDelivery(
  OperationAccess operation,
  DeliveryCommand command, {
  Json? receipt,
}) {
  final order = operation.orders
      .where((o) => o.dispatchId == command.dispatchId)
      .firstOrNull;
  if (order == null) return operation;
  final complete = command.kind == 'complete';
  final items = (command.body['items'] as List? ?? []).cast<Json>();
  final progress = receipt?['deliveryProgress'] != null
      ? OrderDeliveryProgress.fromJson(receipt!['deliveryProgress'] as Json)
      : complete
      ? order.deliveryProgress?.confirm(items)
      : order.deliveryProgress;
  final remaining = <DeliveryLine>[];
  var delivered = 0;
  final fullDelta = <String, int>{}, emptyDelta = <String, int>{};
  final returned = (command.body['containerReturns'] as List? ?? [])
      .cast<Json>();
  final debtDelta = <String, int>{};
  for (final item in items) {
    final line = order.lines.singleWhere((i) => i.id == item['orderItemId']);
    final q = item['deliveredQuantity'] as int,
        c = item['collectedQuantity'] as int;
    if (q < line.quantity) {
      remaining.add(
        DeliveryLine(
          line.id,
          line.productId,
          line.name,
          line.mode,
          line.quantity - q,
          line.mode == 'exchange'
              ? (line.deferred - (q - c)).clamp(0, line.quantity - q)
              : 0,
          line.unitCents,
        ),
      );
    }
    delivered += q * line.unitCents;
    if (line.mode == 'exchange') {
      debtDelta.update(line.productId, (v) => v + q - c, ifAbsent: () => q - c);
    }
    fullDelta.update(
      line.productId,
      (v) => v - (line.mode == 'empty_container' ? 0 : q),
      ifAbsent: () => -(line.mode == 'empty_container' ? 0 : q),
    );
    emptyDelta.update(
      line.productId,
      (v) => v + c - (line.mode == 'empty_container' ? q : 0),
      ifAbsent: () => c - (line.mode == 'empty_container' ? q : 0),
    );
  }
  final next = receipt?['nextTrip'] as Json?;
  final continues =
      complete &&
      remaining.isNotEmpty &&
      operation.shift?.status == 'open' &&
      (receipt == null || next != null);
  final nextLines = next == null
      ? remaining
      : (next['items'] as List)
            .cast<Json>()
            .map(DeliveryLine.fromJson)
            .toList();
  final allCached =
      operation.orders
          .where(
            (o) =>
                !operation.activeOrdersOnly || o.dispatchStatus != 'delivered',
          )
          .length ==
      operation.ordersTotal;
  for (final row in returned) {
    final product = row['productId'] as String,
        quantity = row['quantity'] as int;
    emptyDelta.update(product, (v) => v + quantity, ifAbsent: () => quantity);
    debtDelta.update(product, (v) => v - quantity, ifAbsent: () => -quantity);
  }
  Map<String, int> updatedDebts(DriverOrder current) => {
    for (final product in {
      ...current.containerReturnBalances.keys,
      ...current.lines.map((i) => i.productId),
    })
      product:
          ((current.containerReturnBalances[product] ?? 0) +
                  (debtDelta[product] ?? 0))
              .clamp(0, 9223372036854775807),
  };
  DriverOrder updateDebts(DriverOrder current) => current.withDeliveryProgress(
    current.id == order.id ? progress : current.deliveryProgress,
    containerBalances:
        complete &&
            (current.id == order.id ||
                (order.customerId != null &&
                    current.customerId == order.customerId))
        ? updatedDebts(current)
        : null,
  );
  final nextPending = next == null
      ? remaining
            .map((i) => i.productId)
            .toSet()
            .map((id) {
              final lines = remaining.where((i) => i.productId == id);
              final balance = operation.cargo
                  .where((b) => b.productId == id)
                  .firstOrNull;
              final others = operation.orders
                  .where(
                    (o) =>
                        o.dispatchId != order.dispatchId &&
                        o.dispatchStatus != 'delivered',
                  )
                  .expand((o) => o.lines)
                  .where((i) => i.productId == id);
              final full = lines
                  .where((i) => i.mode != 'empty_container')
                  .fold<int>(0, (s, i) => s + i.quantity);
              final empty = lines
                  .where((i) => i.mode == 'empty_container')
                  .fold<int>(0, (s, i) => s + i.quantity);
              final freeFull = allCached
                  ? ((balance?.full ?? 0) +
                            (fullDelta[id] ?? 0) -
                            others
                                .where((i) => i.mode != 'empty_container')
                                .fold<int>(0, (s, i) => s + i.quantity))
                        .clamp(0, full)
                  : 0;
              final freeEmpty = allCached
                  ? ((balance?.empty ?? 0) +
                            (emptyDelta[id] ?? 0) -
                            others
                                .where((i) => i.mode == 'empty_container')
                                .fold<int>(0, (s, i) => s + i.quantity))
                        .clamp(0, empty)
                  : 0;
              return OrderCargoPending(
                lines.first.name,
                full - freeFull,
                empty - freeEmpty,
                productId: id,
                productKind: lines.first.mode == 'unit'
                    ? 'standard'
                    : 'container',
              );
            })
            .where((p) => p.full > 0 || p.empty > 0)
            .toList()
      : ((next['assignment'] as Json)['pendingCargo'] as List)
            .cast<Json>()
            .map(OrderCargoPending.fromJson)
            .toList();
  return OperationAccess(
    operation.active,
    operation.shift,
    operation.vehicles,
    ordersTotal:
        operation.ordersTotal +
        (continues ? 1 : 0) -
        (operation.activeOrdersOnly && complete ? 1 : 0),
    ordersPage: operation.ordersPage,
    activeOrdersOnly: operation.activeOrdersOnly,
    completedTotal: operation.completedTotal == null
        ? null
        : operation.completedTotal! + (complete ? 1 : 0),
    completedPage: operation.completedPage,
    cargo:
        [
              ...operation.cargo,
              for (final row in returned)
                if (!operation.cargo.any(
                  (c) => c.productId == row['productId'],
                ))
                  CargoBalance(
                    row['productId'] as String,
                    order.lines
                        .firstWhere((i) => i.productId == row['productId'])
                        .name,
                    0,
                    0,
                  ),
            ]
            .map(
              (c) => CargoBalance(
                c.productId,
                c.name,
                c.full + (fullDelta[c.productId] ?? 0),
                c.empty + (emptyDelta[c.productId] ?? 0),
                productKind: c.productKind,
                reservedFull: complete && allCached
                    ? operation.orders
                          .where(
                            (o) =>
                                o.dispatchId != order.dispatchId &&
                                o.dispatchStatus != 'delivered',
                          )
                          .expand((o) => o.lines)
                          .followedBy(continues ? nextLines : <DeliveryLine>[])
                          .where(
                            (i) =>
                                i.productId == c.productId &&
                                i.mode != 'empty_container',
                          )
                          .fold<int>(0, (s, i) => s + i.quantity)
                          .clamp(0, c.full + (fullDelta[c.productId] ?? 0))
                    : (c.reservedFull -
                              (complete
                                  ? order.lines
                                        .where(
                                          (i) =>
                                              i.productId == c.productId &&
                                              i.mode != 'empty_container',
                                        )
                                        .fold<int>(0, (v, i) => v + i.quantity)
                                  : 0))
                          .clamp(0, c.full + (fullDelta[c.productId] ?? 0)),
                reservedEmpty: complete && allCached
                    ? operation.orders
                          .where(
                            (o) =>
                                o.dispatchId != order.dispatchId &&
                                o.dispatchStatus != 'delivered',
                          )
                          .expand((o) => o.lines)
                          .followedBy(continues ? nextLines : <DeliveryLine>[])
                          .where(
                            (i) =>
                                i.productId == c.productId &&
                                i.mode == 'empty_container',
                          )
                          .fold<int>(0, (s, i) => s + i.quantity)
                          .clamp(0, c.empty + (emptyDelta[c.productId] ?? 0))
                    : (c.reservedEmpty -
                              (complete
                                  ? order.lines
                                        .where(
                                          (i) =>
                                              i.productId == c.productId &&
                                              i.mode == 'empty_container',
                                        )
                                        .fold<int>(0, (v, i) => v + i.quantity)
                                  : 0))
                          .clamp(0, c.empty + (emptyDelta[c.productId] ?? 0)),
              ),
            )
            .toList(),
    orders: [
      ...operation.orders.map(
        (o) => o.dispatchId != order.dispatchId
            ? updateDebts(o)
            : DriverOrder(
                o.id,
                o.number,
                o.customer,
                o.phone,
                o.address,
                o.payment,
                o.total,
                o.items,
                o.notes,
                destination: o.destination,
                pendingCargo: complete ? const [] : o.pendingCargo,
                deliveryProgress: progress,
                dispatchId: o.dispatchId,
                dispatchNumber: o.dispatchNumber,
                dispatchStatus:
                    receipt?['status'] as String? ??
                    (complete ? 'delivered' : 'in_delivery'),
                dispatchVersion:
                    receipt?['version'] as int? ?? o.dispatchVersion + 1,
                allowPayLater: o.allowPayLater,
                allowContainerReturnLater: o.allowContainerReturnLater,
                customerId: o.customerId,
                containerReturnBalances: updatedDebts(o),
                containerReturns: complete
                    ? (receipt?['containerReturns'] as List? ??
                              returned
                                  .map(
                                    (r) => {
                                      ...r,
                                      'productName': order.lines
                                          .firstWhere(
                                            (i) =>
                                                i.productId == r['productId'],
                                          )
                                          .name,
                                    },
                                  )
                                  .toList())
                          .cast<Json>()
                          .map(CollectedContainerReturn.fromJson)
                          .toList()
                    : o.containerReturns,
                lines: o.lines,
                outcomes: complete
                    ? items.map(DeliveryOutcome.fromJson).toList()
                    : o.outcomes,
                deliveredCents: complete ? delivered : o.deliveredCents,
                paidCents: complete
                    ? ((command.body['paidAmount'] as num) * 100).round()
                    : o.paidCents,
              ),
      ),
      if (continues)
        DriverOrder(
          order.id,
          order.number,
          order.customer,
          order.phone,
          order.address,
          order.payment,
          order.total,
          nextLines
              .map(
                (i) =>
                    '${i.quantity} × ${i.name} · ${i.mode == 'exchange'
                        ? 'Carga'
                        : i.mode == 'full_container'
                        ? 'Recipiente + Carga'
                        : i.mode == 'unit'
                        ? 'Venda por Unidade'
                        : 'Somente Recipiente'}',
              )
              .toList(),
          order.notes,
          destination: order.destination,
          dispatchId:
              next?['id'] as String? ?? command.body['operationId'] as String,
          dispatchNumber: next?['number'] as int?,
          dispatchStatus: next?['status'] as String? ?? 'assigned',
          dispatchVersion: next?['version'] as int? ?? 1,
          allowPayLater: order.allowPayLater,
          allowContainerReturnLater: order.allowContainerReturnLater,
          customerId: order.customerId,
          containerReturnBalances: updatedDebts(order),
          lines: nextLines,
          pendingCargo: nextPending,
          deliveryProgress: progress,
        ),
    ],
  );
}
