import 'route_models.dart';

typedef Json = Map<String, dynamic>;

class Company {
  const Company({required this.id, required this.name});
  final String id;
  final String name;
  factory Company.fromJson(Json json) =>
      Company(id: json['id'] as String, name: json['name'] as String);
}

class Person {
  const Person({
    required this.id,
    required this.name,
    required this.phone,
    required this.companies,
  });
  final String id;
  final String name;
  final String phone;
  final List<Company> companies;
  factory Person.fromJson(Json json) => Person(
    id: json['id'] as String,
    name: json['name'] as String? ?? 'Minha Conta',
    phone: json['phoneNumber'] as String? ?? '',
    companies: (json['tenants'] as List<dynamic>)
        .cast<Json>()
        .where((c) => c['isActive'] == true)
        .map(Company.fromJson)
        .toList(growable: false),
  );
}

class Branch {
  const Branch({required this.id, required this.name, required this.address});
  final String id;
  final String name;
  final String address;
  factory Branch.fromJson(Json json) => Branch(
    id: json['id'] as String,
    name: json['name'] as String,
    address: json['address'] as String,
  );
}

class CompanyScope {
  const CompanyScope({
    required this.companyId,
    required this.allBranches,
    required this.branchIds,
    required this.permissions,
  });
  final String companyId;
  final bool allBranches;
  final List<String> branchIds;
  final List<String> permissions;
  factory CompanyScope.fromJson(Json json) => CompanyScope(
    companyId: json['tenantId'] as String,
    allBranches: json['allUnits'] as bool,
    branchIds: (json['unitIds'] as List<dynamic>).cast<String>(),
    permissions: (json['permissions'] as List<dynamic>).cast<String>(),
  );
}

class CompanyAccess {
  const CompanyAccess(this.scope, this.branches);
  final CompanyScope scope;
  final List<Branch> branches;
}

class ActiveShift {
  const ActiveShift(this.id, this.companyId, this.branchId);
  final String id;
  final String companyId;
  final String branchId;
  factory ActiveShift.fromJson(Json json) => ActiveShift(
    json['id'] as String,
    json['tenantId'] as String,
    json['unitId'] as String,
  );
}

class ShiftVehicle {
  const ShiftVehicle(this.id, this.name, this.plate, {this.type = 'other'});
  final String id;
  final String name;
  final String plate;
  final String type;
  factory ShiftVehicle.fromJson(Json json) => ShiftVehicle(
    json['id'] as String,
    json['name'] as String,
    json['plate'] as String,
    type: json['type'] as String? ?? 'other',
  );
}

class OperationalShift {
  const OperationalShift({
    required this.id,
    required this.branchId,
    required this.branchName,
    required this.vehicleName,
    required this.vehiclePlate,
    this.vehicleType = 'other',
    this.branchLocation,
    required this.status,
    required this.openedAt,
    required this.version,
  });
  final String id;
  final String branchId;
  final String branchName;
  final String vehicleName;
  final String vehiclePlate;
  final String vehicleType;
  final RoutePoint? branchLocation;
  final String status;
  final DateTime openedAt;
  final int version;
  factory OperationalShift.fromJson(Json json) => OperationalShift(
    id: json['id'] as String,
    branchId: json['unitId'] as String,
    branchName: json['unitName'] as String,
    vehicleName: json['vehicleName'] as String,
    vehiclePlate: json['vehiclePlate'] as String,
    vehicleType: json['vehicleType'] as String? ?? 'other',
    branchLocation: json['unitLocation'] == null
        ? null
        : RoutePoint.fromJson(json['unitLocation'] as Json),
    status: json['status'] as String,
    openedAt: DateTime.parse(json['openedAt'] as String),
    version: json['version'] as int,
  );
}

class OperationAccess {
  const OperationAccess(
    this.active,
    this.shift,
    this.vehicles, {
    this.cargo = const [],
    this.orders = const [],
    this.ordersTotal = 0,
    this.ordersPage = 1,
    this.activeOrdersOnly = false,
    this.completedTotal,
    this.completedPage = 1,
  });
  final ActiveShift? active;
  final OperationalShift? shift;
  final List<ShiftVehicle> vehicles;
  final List<CargoBalance> cargo;
  final List<DriverOrder> orders;
  final int ordersTotal;
  final int ordersPage;
  final bool activeOrdersOnly;
  final int? completedTotal;
  final int completedPage;

  OperationAccess withOrders(
    List<DriverOrder> rows, {
    int? completedTotal,
    int? completedPage,
  }) => OperationAccess(
    active,
    shift,
    vehicles,
    cargo: cargo,
    orders: rows,
    ordersTotal: ordersTotal,
    ordersPage: ordersPage,
    activeOrdersOnly: activeOrdersOnly,
    completedTotal: completedTotal ?? this.completedTotal,
    completedPage: completedPage ?? this.completedPage,
  );
}

class DriverOrderPage {
  const DriverOrderPage(this.items, this.total, this.page);
  final List<DriverOrder> items;
  final int total, page;
  factory DriverOrderPage.fromJson(Json json) => DriverOrderPage(
    (json['items'] as List)
        .cast<Json>()
        .map(DriverOrder.fromJson)
        .toList(growable: false),
    json['total'] as int,
    json['page'] as int,
  );
}

class CargoBalance {
  const CargoBalance(
    this.productId,
    this.name,
    this.full,
    this.empty, {
    this.reservedFull = 0,
    this.reservedEmpty = 0,
    this.productKind = 'container',
  });
  final String productId;
  final String name, productKind;
  final int full;
  final int empty;
  final int reservedFull;
  final int reservedEmpty;
  factory CargoBalance.fromJson(Json json) => CargoBalance(
    json['productId'] as String,
    json['name'] as String,
    json['fullQuantity'] as int,
    json['emptyQuantity'] as int,
    reservedFull: json['reservedFull'] as int? ?? 0,
    reservedEmpty: json['reservedEmpty'] as int? ?? 0,
    productKind: json['productKind'] as String? ?? 'container',
  );
}

class OrderCargoPending {
  const OrderCargoPending(
    this.productName,
    this.full,
    this.empty, {
    this.productId,
    this.productKind = 'container',
  });
  final String? productId;
  final String productName, productKind;
  final int full;
  final int empty;
  String get quantity => [
    if (full > 0)
      productKind == 'standard'
          ? '$full ${full == 1 ? 'unidade' : 'unidades'}'
          : '$full ${full == 1 ? 'cheio' : 'cheios'}',
    if (empty > 0) '$empty ${empty == 1 ? 'vazio' : 'vazios'}',
  ].join(' · ');
  factory OrderCargoPending.fromJson(Json json) => OrderCargoPending(
    json['productName'] as String,
    json['missingFull'] as int,
    json['missingEmpty'] as int,
    productId: json['productId'] as String?,
    productKind: json['productKind'] as String? ?? 'container',
  );
}

class DeliveryPendingItem {
  const DeliveryPendingItem(
    this.id,
    this.productId,
    this.name,
    this.mode,
    this.quantity,
  );
  final String id, productId, name, mode;
  final int quantity;
  String get modeLabel => switch (mode) {
    'exchange' => 'Carga',
    'full_container' => 'Recipiente + Carga',
    'unit' => 'Venda por Unidade',
    _ => 'Somente Recipiente',
  };
  factory DeliveryPendingItem.fromJson(Json j) => DeliveryPendingItem(
    j['orderItemId'] as String,
    j['productId'] as String,
    j['productName'] as String,
    j['mode'] as String,
    j['quantity'] as int,
  );
  Json toJson() => {
    'orderItemId': id,
    'productId': productId,
    'productName': name,
    'mode': mode,
    'quantity': quantity,
  };
}

class OrderDeliveryProgress {
  const OrderDeliveryProgress(this.ordered, this.delivered, this.pendingItems);
  final int ordered, delivered;
  final List<DeliveryPendingItem> pendingItems;
  int get pending => ordered - delivered;
  factory OrderDeliveryProgress.fromJson(Json j) => OrderDeliveryProgress(
    j['orderedQuantity'] as int,
    j['deliveredQuantity'] as int,
    (j['pendingItems'] as List)
        .cast<Json>()
        .map(DeliveryPendingItem.fromJson)
        .toList(),
  );
  Json toJson() => {
    'orderedQuantity': ordered,
    'deliveredQuantity': delivered,
    'pendingItems': pendingItems.map((i) => i.toJson()).toList(),
  };
  OrderDeliveryProgress confirm(List<Json> outcomes) {
    final quantities = {
      for (final item in outcomes)
        item['orderItemId'] as String: item['deliveredQuantity'] as int,
    };
    final remaining = pendingItems
        .map(
          (i) => DeliveryPendingItem(
            i.id,
            i.productId,
            i.name,
            i.mode,
            (i.quantity - (quantities[i.id] ?? 0)).clamp(0, i.quantity),
          ),
        )
        .where((i) => i.quantity > 0)
        .toList();
    return OrderDeliveryProgress(
      ordered,
      delivered +
          pendingItems.fold<int>(
            0,
            (sum, i) => sum + (quantities[i.id] ?? 0).clamp(0, i.quantity),
          ),
      remaining,
    );
  }
}

class DeliveryOutcome {
  const DeliveryOutcome(this.lineId, this.delivered, this.collected);
  final String lineId;
  final int delivered, collected;
  factory DeliveryOutcome.fromJson(Json j) => DeliveryOutcome(
    j['orderItemId'] as String,
    j['deliveredQuantity'] as int,
    j['collectedQuantity'] as int,
  );
  Json toJson() => {
    'orderItemId': lineId,
    'deliveredQuantity': delivered,
    'collectedQuantity': collected,
  };
}

class CollectedContainerReturn {
  const CollectedContainerReturn(
    this.productId,
    this.productName,
    this.quantity,
  );
  final String productId, productName;
  final int quantity;
  factory CollectedContainerReturn.fromJson(Json json) =>
      CollectedContainerReturn(
        json['productId'] as String,
        json['productName'] as String,
        json['quantity'] as int,
      );
  Json toJson() => {
    'productId': productId,
    'productName': productName,
    'quantity': quantity,
  };
}

class DriverOrder {
  const DriverOrder(
    this.id,
    this.number,
    this.customer,
    this.phone,
    this.address,
    this.payment,
    this.total,
    this.items,
    this.notes, {
    this.pendingCargo = const [],
    this.dispatchId,
    this.dispatchNumber,
    this.dispatchStatus = 'assigned',
    this.dispatchVersion = 1,
    this.allowPayLater = false,
    this.allowContainerReturnLater,
    this.lines = const [],
    this.deliveredCents = 0,
    this.paidCents = 0,
    this.deliveryProgress,
    this.outcomes = const [],
    this.customerId,
    this.containerReturnBalances = const {},
    this.containerReturns = const [],
    this.destination,
  });
  final String id;
  final int number;
  final String customer;
  final String phone;
  final String address;
  final String payment;
  final double total;
  final List<String> items;
  final String? notes;
  final DeliveryDestination? destination;
  final List<OrderCargoPending> pendingCargo;
  final String? dispatchId;
  final int? dispatchNumber;
  final String dispatchStatus;
  final int dispatchVersion;
  final bool allowPayLater;
  // Older offline caches only carried the planned allowance per line.
  final bool? allowContainerReturnLater;
  int deferredLimit(DeliveryLine line) => line.mode != 'exchange'
      ? 0
      : allowContainerReturnLater == true
      ? line.quantity
      : allowContainerReturnLater == false
      ? 0
      : line.deferred;
  final List<DeliveryLine> lines;
  final int deliveredCents, paidCents;
  final OrderDeliveryProgress? deliveryProgress;
  final List<DeliveryOutcome> outcomes;
  final String? customerId;
  final Map<String, int> containerReturnBalances;
  final List<CollectedContainerReturn> containerReturns;
  bool get hasPendingCargo =>
      dispatchStatus != 'delivered' &&
      pendingCargo.any((item) => item.full > 0 || item.empty > 0);
  bool get isContinuation =>
      dispatchStatus == 'assigned' && (deliveryProgress?.delivered ?? 0) > 0;
  String get actionLabel => dispatchStatus == 'in_delivery'
      ? 'Confirmar Entrega'
      : isContinuation
      ? 'Iniciar Continuação'
      : 'Iniciar Entrega';
  DriverOrder withDeliveryProgress(
    OrderDeliveryProgress? progress, {
    Map<String, int>? containerBalances,
  }) => DriverOrder(
    id,
    number,
    customer,
    phone,
    address,
    payment,
    total,
    items,
    notes,
    pendingCargo: pendingCargo,
    dispatchId: dispatchId,
    dispatchNumber: dispatchNumber,
    dispatchStatus: dispatchStatus,
    dispatchVersion: dispatchVersion,
    allowPayLater: allowPayLater,
    allowContainerReturnLater: allowContainerReturnLater,
    lines: lines,
    deliveredCents: deliveredCents,
    paidCents: paidCents,
    deliveryProgress: progress,
    outcomes: outcomes,
    customerId: customerId,
    containerReturnBalances: containerBalances ?? containerReturnBalances,
    containerReturns: containerReturns,
    destination: destination,
  );
  String get statusLabel => switch (dispatchStatus) {
    'in_delivery' => 'Em Entrega',
    'delivered' => 'Viagem Concluída',
    _ => isContinuation ? 'Continuação Pendente' : 'Atribuído',
  };
  factory DriverOrder.fromJson(Json json) {
    final address = json['address'] as Json;
    final details = address['addressDetails'] as Json;
    final method = switch (json['paymentMethod']) {
      'cash' => 'Dinheiro',
      'card' => 'Cartão',
      'pix' => 'Pix',
      _ => 'A combinar',
    };
    return DriverOrder(
      json['id'] as String,
      json['number'] as int,
      json['customerName'] as String,
      json['customerPhoneNumber'] as String,
      '${address['label']} · ${details['street']}, ${details['number']}\n${details['neighborhood']} · ${details['city']}/${details['state']} · CEP ${details['postalCode']}'
          '${address['complement'] == null ? '' : '\n${address['complement']}'}${address['reference'] == null ? '' : '\nReferência: ${address['reference']}'}',
      '${json['paymentTiming'] == 'later' ? 'Pagamento posterior' : 'Na entrega'} · $method',
      (json['total'] as num).toDouble(),
      (json['items'] as List<dynamic>)
          .cast<Json>()
          .map((item) {
            final mode = switch (item['mode']) {
              'exchange' => 'Carga',
              'full_container' => 'Recipiente + Carga',
              'unit' => 'Venda por Unidade',
              _ => 'Somente Recipiente',
            };
            return '${item['quantity']} × ${item['productName']} · $mode\n${item['instruction']}';
          })
          .toList(growable: false),
      json['notes'] as String?,
      destination: json['destination'] == null
          ? null
          : DeliveryDestination.fromJson(json['destination'] as Json),
      deliveryProgress: json['deliveryProgress'] == null
          ? null
          : OrderDeliveryProgress.fromJson(json['deliveryProgress'] as Json),
      dispatchId: json['dispatchId'] as String?,
      dispatchNumber: json['dispatchNumber'] as int?,
      dispatchStatus:
          ((json['dispatches'] as List?)?.firstOrNull as Json?)?['status']
              as String? ??
          'assigned',
      dispatchVersion:
          ((json['dispatches'] as List?)?.firstOrNull as Json?)?['version']
              as int? ??
          1,
      allowPayLater: json['allowPayLaterSnapshot'] == true,
      customerId: json['customerId'] as String?,
      containerReturnBalances: {
        for (final row
            in (json['containerReturnBalances'] as List? ?? []).cast<Json>())
          row['productId'] as String: row['pendingQuantity'] as int,
      },
      containerReturns:
          ((((json['dispatches'] as List?)?.firstOrNull
                          as Json?)?['containerReturns']
                      as List?) ??
                  [])
              .cast<Json>()
              .map(CollectedContainerReturn.fromJson)
              .toList(),
      allowContainerReturnLater:
          json['allowContainerReturnLaterSnapshot'] == true,
      outcomes:
          ((((json['dispatches'] as List?)?.firstOrNull as Json?)?['outcome']
                      as List?) ??
                  [])
              .cast<Json>()
              .map(DeliveryOutcome.fromJson)
              .toList(),
      lines: (json['items'] as List)
          .cast<Json>()
          .map(DeliveryLine.fromJson)
          .toList(),
      deliveredCents:
          ((((json['dispatches'] as List?)?.firstOrNull
                              as Json?)?['deliveredAmount']
                          as num? ??
                      0) *
                  100)
              .round(),
      paidCents:
          ((((json['dispatches'] as List?)?.firstOrNull as Json?)?['paidAmount']
                          as num? ??
                      0) *
                  100)
              .round(),
      pendingCargo:
          (((json['assignment'] as Json?)?['pendingCargo'] as List<dynamic>?) ??
                  [])
              .cast<Json>()
              .map(OrderCargoPending.fromJson)
              .toList(growable: false),
    );
  }
}

class DeliveryLine {
  const DeliveryLine(
    this.id,
    this.productId,
    this.name,
    this.mode,
    this.quantity,
    this.deferred,
    this.unitCents,
  );
  final String id, productId, name, mode;
  final int quantity, deferred, unitCents;
  String get modeLabel => switch (mode) {
    'exchange' => 'Carga',
    'full_container' => 'Recipiente + Carga',
    'unit' => 'Venda por Unidade',
    _ => 'Somente Recipiente',
  };
  factory DeliveryLine.fromJson(Json json) => DeliveryLine(
    json['id'] as String,
    json['productId'] as String,
    json['productName'] as String,
    json['mode'] as String,
    json['quantity'] as int,
    json['deferredContainerQuantity'] as int,
    ((json['unitPrice'] as num) * 100).round(),
  );
}

String stockQuantities(int full, int empty, String kind) => kind == 'standard'
    ? '$full ${full == 1 ? 'unidade' : 'unidades'}'
    : '$full ${full == 1 ? 'cheio' : 'cheios'} · $empty ${empty == 1 ? 'vazio' : 'vazios'}';
String cargoSummary(List<CargoBalance> cargo) {
  final containers = cargo.where((c) => c.productKind != 'standard');
  final units = cargo.where((c) => c.productKind == 'standard');
  return [
    if (containers.isNotEmpty)
      stockQuantities(
        containers.fold<int>(0, (n, c) => n + c.full),
        containers.fold<int>(0, (n, c) => n + c.empty),
        'container',
      ),
    if (units.isNotEmpty || cargo.isEmpty)
      stockQuantities(units.fold<int>(0, (n, c) => n + c.full), 0, 'standard'),
  ].join(' · ');
}
