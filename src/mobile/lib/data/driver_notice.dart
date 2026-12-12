class DriverNotice {
  const DriverNotice({
    required this.id,
    required this.tenantId,
    required this.unitId,
    required this.shiftId,
    required this.recipientUserId,
    required this.kind,
    required this.createdAt,
    this.orderId,
    this.orderNumber,
    this.dispatchId,
  });
  final String id, tenantId, unitId, shiftId, recipientUserId, kind;
  final String? orderId, dispatchId;
  final int? orderNumber;
  final DateTime createdAt;
  String get key => '$tenantId/$shiftId/$kind/$id';
  String get scopeKey => '$recipientUserId/$tenantId/$unitId/$shiftId';
  String get orderLabel => '#${orderNumber.toString().padLeft(6, '0')}';
  String get title => switch (kind) {
    'assigned' => 'Nova Entrega',
    'withdrawn' => 'Atribuição Retirada',
    _ => 'Itinerário Atualizado',
  };
  String get body => switch (kind) {
    'assigned' => 'O pedido $orderLabel foi atribuído a você.',
    'withdrawn' => 'O pedido $orderLabel foi retirado das suas entregas.',
    _ => 'A central alterou a sequência das entregas. Confira seu itinerário.',
  };
  Map<String, dynamic> toJson() => {
    'id': id,
    'tenantId': tenantId,
    'unitId': unitId,
    'shiftId': shiftId,
    'recipientUserId': recipientUserId,
    'kind': kind,
    'orderId': orderId,
    'orderNumber': orderNumber,
    'dispatchId': dispatchId,
    'createdAt': createdAt.toUtc().toIso8601String(),
  };
  static DriverNotice? parse(Object? value) {
    if (value is! Map) return null;
    final kind = value['kind'];
    if (!const [
      'assigned',
      'withdrawn',
      'itinerary_reordered',
    ].contains(kind)) {
      return null;
    }
    bool identifier(Object? v) =>
        v is String && RegExp(r'^[a-zA-Z0-9_-]{1,64}$').hasMatch(v);
    for (final key in [
      'id',
      'tenantId',
      'unitId',
      'shiftId',
      'recipientUserId',
    ]) {
      if (!identifier(value[key])) return null;
    }
    if (value['dispatchId'] != null && !identifier(value['dispatchId'])) {
      return null;
    }
    if (value['orderId'] != null && !identifier(value['orderId'])) return null;
    if (value['orderNumber'] != null &&
        (value['orderNumber'] is! int || (value['orderNumber'] as int) < 1)) {
      return null;
    }
    if (kind != 'itinerary_reordered' &&
        (!identifier(value['orderId']) ||
            value['orderNumber'] is! int ||
            (value['orderNumber'] as int) < 1)) {
      return null;
    }
    final date = value['createdAt'];
    final createdAt = date is String ? DateTime.tryParse(date) : null;
    if (createdAt == null) return null;
    return DriverNotice(
      id: value['id'] as String,
      tenantId: value['tenantId'] as String,
      unitId: value['unitId'] as String,
      shiftId: value['shiftId'] as String,
      recipientUserId: value['recipientUserId'] as String,
      kind: kind as String,
      orderId: value['orderId'] as String?,
      orderNumber: value['orderNumber'] as int?,
      dispatchId: value['dispatchId'] as String?,
      createdAt: createdAt,
    );
  }
}
