class RoutePoint {
  const RoutePoint(this.latitude, this.longitude);
  final double latitude, longitude;
  bool get valid =>
      latitude.isFinite &&
      longitude.isFinite &&
      latitude.abs() <= 90 &&
      longitude.abs() <= 180;
  Map<String, dynamic> toJson() => {
    'latitude': latitude,
    'longitude': longitude,
  };
  factory RoutePoint.fromJson(Map<String, dynamic> json) {
    final point = RoutePoint(
      (json['latitude'] as num).toDouble(),
      (json['longitude'] as num).toDouble(),
    );
    if (!point.valid) throw const FormatException('Coordenada inválida.');
    return point;
  }
  @override
  bool operator ==(Object other) =>
      other is RoutePoint &&
      latitude == other.latitude &&
      longitude == other.longitude;
  @override
  int get hashCode => Object.hash(latitude, longitude);
}

class DeliveryDestination extends RoutePoint {
  const DeliveryDestination(
    super.latitude,
    super.longitude, {
    this.version = 0,
  });
  final int version;
  factory DeliveryDestination.fromJson(Map<String, dynamic> json) {
    final point = RoutePoint.fromJson(json);
    return DeliveryDestination(
      point.latitude,
      point.longitude,
      version: json['version'] as int? ?? 0,
    );
  }
  @override
  Map<String, dynamic> toJson() => {...super.toJson(), 'version': version};
}

class DeliveryRoute {
  const DeliveryRoute({
    required this.orderId,
    required this.shiftId,
    required this.origin,
    required this.destination,
    required this.calculatedAt,
    required this.originCapturedAt,
    required this.mode,
    required this.lines,
    required this.distanceMeters,
    required this.durationSeconds,
    this.stops = const [],
    this.itineraryVersion,
  });
  final String orderId, shiftId, mode;
  final RoutePoint origin, destination;
  final DateTime calculatedAt, originCapturedAt;
  final List<List<RoutePoint>> lines;
  final double distanceMeters, durationSeconds;
  final List<ItineraryStop> stops;
  final String? itineraryVersion;
  factory DeliveryRoute.fromJson(Map<String, dynamic> json) {
    var count = 0;
    final lines = (json['coordinates'] as List)
        .map(
          (line) => (line as List)
              .map((entry) {
                final p = entry as List;
                if (p.length != 2 || ++count > 10000) {
                  throw const FormatException('Percurso inválido.');
                }
                final point = RoutePoint(
                  (p[1] as num).toDouble(),
                  (p[0] as num).toDouble(),
                );
                if (!point.valid) {
                  throw const FormatException('Percurso inválido.');
                }
                return point;
              })
              .toList(growable: false),
        )
        .toList(growable: false);
    final distance = (json['distanceMeters'] as num).toDouble(),
        duration = (json['durationSeconds'] as num).toDouble();
    if (lines.isEmpty ||
        lines.any((line) => line.length < 2) ||
        !distance.isFinite ||
        distance < 0 ||
        !duration.isFinite ||
        duration < 0) {
      throw const FormatException('Percurso inválido.');
    }
    return DeliveryRoute(
      orderId: json['orderId'] as String,
      shiftId: json['shiftId'] as String,
      origin: RoutePoint.fromJson(json['origin'] as Map<String, dynamic>),
      destination: RoutePoint.fromJson(
        json['destination'] as Map<String, dynamic>,
      ),
      calculatedAt: DateTime.parse(json['calculatedAt'] as String),
      originCapturedAt: DateTime.parse(json['originCapturedAt'] as String),
      mode: json['mode'] as String,
      lines: lines,
      distanceMeters: distance,
      durationSeconds: duration,
      stops: (json['stops'] as List? ?? const [])
          .map(
            (s) => ItineraryStop.fromJson(Map<String, dynamic>.from(s as Map)),
          )
          .toList(growable: false),
      itineraryVersion: json['itineraryVersion'] as String?,
    );
  }
  String get distanceLabel => distanceMeters < 1000
      ? '${distanceMeters.round()} m'
      : '${(distanceMeters / 1000).toStringAsFixed(1).replaceAll('.', ',')} km';
  String get durationLabel {
    final minutes = (durationSeconds / 60).ceil().clamp(1, 99999);
    return minutes < 60
        ? '$minutes min'
        : '${minutes ~/ 60}h${minutes % 60 == 0 ? '' : ' ${minutes % 60} min'}';
  }
}

class ItineraryStop {
  const ItineraryStop({
    required this.dispatchId,
    required this.orderId,
    required this.number,
    required this.tripNumber,
    required this.customer,
    required this.address,
    required this.status,
    this.destination,
    this.pendingCargo = const [],
  });
  final String dispatchId, orderId, customer, address, status;
  final int number, tripNumber;
  final RoutePoint? destination;
  final List<String> pendingCargo;
  factory ItineraryStop.fromJson(Map<String, dynamic> json) => ItineraryStop(
    dispatchId: json['dispatchId'] as String,
    orderId: json['orderId'] as String,
    number: json['orderNumber'] as int,
    tripNumber: json['tripNumber'] as int,
    customer: json['customerName'] as String,
    address: json['address'] as String,
    status: json['status'] as String,
    destination: json['destination'] == null
        ? null
        : RoutePoint.fromJson(
            Map<String, dynamic>.from(json['destination'] as Map),
          ),
    pendingCargo: (json['pendingCargo'] as List? ?? const [])
        .map(
          (v) => v['productKind'] == 'standard'
              ? '${v['productName']}: ${v['missingFull']} unidades pendentes'
              : '${v['productName']}: ${v['missingFull']} cheios · ${v['missingEmpty']} vazios pendentes',
        )
        .toList(growable: false),
  );
}

class DriverItinerary {
  const DriverItinerary(
    this.shiftId,
    this.driverName,
    this.version,
    this.canEdit,
    this.stops,
  );
  final String shiftId, driverName, version;
  final bool canEdit;
  final List<ItineraryStop> stops;
  factory DriverItinerary.fromJson(Map<String, dynamic> json) =>
      DriverItinerary(
        json['shiftId'] as String,
        json['driverName'] as String,
        json['version'] as String,
        json['canEdit'] as bool,
        (json['stops'] as List)
            .map(
              (s) =>
                  ItineraryStop.fromJson(Map<String, dynamic>.from(s as Map)),
            )
            .toList(growable: false),
      );
}
