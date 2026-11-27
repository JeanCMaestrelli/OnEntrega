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
  const ShiftVehicle(this.id, this.name, this.plate);
  final String id;
  final String name;
  final String plate;
  factory ShiftVehicle.fromJson(Json json) => ShiftVehicle(
    json['id'] as String,
    json['name'] as String,
    json['plate'] as String,
  );
}

class OperationalShift {
  const OperationalShift({
    required this.id,
    required this.branchId,
    required this.branchName,
    required this.vehicleName,
    required this.vehiclePlate,
    required this.status,
    required this.openedAt,
    required this.version,
  });
  final String id;
  final String branchId;
  final String branchName;
  final String vehicleName;
  final String vehiclePlate;
  final String status;
  final DateTime openedAt;
  final int version;
  factory OperationalShift.fromJson(Json json) => OperationalShift(
    id: json['id'] as String,
    branchId: json['unitId'] as String,
    branchName: json['unitName'] as String,
    vehicleName: json['vehicleName'] as String,
    vehiclePlate: json['vehiclePlate'] as String,
    status: json['status'] as String,
    openedAt: DateTime.parse(json['openedAt'] as String),
    version: json['version'] as int,
  );
}

class OperationAccess {
  const OperationAccess(this.active, this.shift, this.vehicles);
  final ActiveShift? active;
  final OperationalShift? shift;
  final List<ShiftVehicle> vehicles;
}
