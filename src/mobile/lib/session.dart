import 'package:flutter/foundation.dart';

import 'dart:math';

import 'data/driver_api.dart';
import 'data/models.dart';

class DriverSession extends ChangeNotifier {
  DriverSession(this._gateway);
  final DriverGateway _gateway;
  Person? person;
  Company? company;
  CompanyAccess? access;
  Branch? branch;
  OperationAccess? operation;
  ({String id, String branch, String vehicle})? _openAttempt;
  bool get canOperate =>
      access?.scope.permissions.contains('shifts.operate') == true;
  bool busy = false;
  String? error;
  int _generation = 0;

  Future<void> signIn(String phone, String password) async {
    if (busy) return;
    final generation = ++_generation;
    busy = true;
    error = null;
    notifyListeners();
    try {
      final result = await _gateway.signIn(phone, password);
      if (generation == _generation) person = result;
    } catch (failure) {
      if (generation == _generation) error = _message(failure);
    } finally {
      if (generation == _generation) {
        busy = false;
        notifyListeners();
      }
    }
  }

  Future<void> selectCompany(Company selected) async {
    if (busy ||
        person == null ||
        !person!.companies.any((c) => c.id == selected.id)) {
      return;
    }
    final generation = ++_generation;
    company = null;
    branch = null;
    access = null;
    operation = null;
    _openAttempt = null;
    error = null;
    busy = true;
    notifyListeners();
    try {
      final result = await _gateway.loadCompany(selected.id);
      if (generation == _generation) {
        company = selected;
        access = result;
      }
    } catch (failure) {
      if (generation == _generation) {
        if (failure is ApiFailure && failure.status == 401) {
          signOut();
          error = failure.message;
          notifyListeners();
        } else {
          error = _message(failure);
        }
      }
    } finally {
      if (generation == _generation) {
        busy = false;
        notifyListeners();
      }
    }
  }

  Future<void> selectBranch(Branch selected) async {
    if (busy ||
        access == null ||
        !access!.branches.any((b) => b.id == selected.id)) {
      return;
    }
    branch = selected;
    operation = null;
    error = null;
    notifyListeners();
    if (canOperate) await refreshOperation();
  }

  Future<void> refreshOperation() async {
    if (busy || company == null || branch == null || !canOperate) return;
    final companyId = company!.id;
    final branchId = branch!.id;
    await _operate(() async {
      final result = await _gateway.loadOperation(companyId, branchId);
      return result;
    });
  }

  Future<void> openShift(ShiftVehicle vehicle) async {
    if (busy ||
        !canOperate ||
        operation == null ||
        operation!.active != null ||
        !operation!.vehicles.any((v) => v.id == vehicle.id) ||
        branch == null ||
        company == null) {
      return;
    }
    final branchId = branch!.id, companyId = company!.id;
    if (_openAttempt?.branch != branchId ||
        _openAttempt?.vehicle != vehicle.id) {
      final bytes = List<int>.generate(16, (_) => Random.secure().nextInt(256));
      bytes[6] = (bytes[6] & 15) | 64;
      bytes[8] = (bytes[8] & 63) | 128;
      final hex = bytes.map((b) => b.toRadixString(16).padLeft(2, '0')).join();
      _openAttempt = (
        id: '${hex.substring(0, 8)}-${hex.substring(8, 12)}-${hex.substring(12, 16)}-${hex.substring(16, 20)}-${hex.substring(20)}',
        branch: branchId,
        vehicle: vehicle.id,
      );
    }
    final attemptId = _openAttempt!.id;
    await _operate(() async {
      final result = await _gateway.openShift(
        companyId,
        branchId,
        vehicle.id,
        attemptId,
      );
      return OperationAccess(
        result.status == 'closed'
            ? null
            : ActiveShift(result.id, companyId, result.branchId),
        result.status == 'closed' ? null : result,
        [],
      );
    });
  }

  Future<void> requestClose() async {
    final shift = operation?.shift;
    if (busy ||
        !canOperate ||
        shift == null ||
        shift.status != 'open' ||
        company == null) {
      return;
    }
    final companyId = company!.id;
    await _operate(() async {
      final result = await _gateway.requestClose(companyId, shift);
      return OperationAccess(
        result.status == 'closed'
            ? null
            : ActiveShift(result.id, companyId, result.branchId),
        result.status == 'closed' ? null : result,
        [],
      );
    });
  }

  Future<void> _operate(Future<OperationAccess> Function() action) async {
    final generation = ++_generation;
    busy = true;
    error = null;
    notifyListeners();
    try {
      final result = await action();
      if (generation == _generation) {
        operation = result;
        _openAttempt = null;
      }
    } catch (failure) {
      if (generation == _generation) {
        if (failure is ApiFailure && failure.status == 401) {
          signOut();
        }
        error = _message(failure);
        notifyListeners();
      }
    } finally {
      if (generation == _generation) {
        busy = false;
        notifyListeners();
      }
    }
  }

  void changeCompany() {
    _generation++;
    company = null;
    access = null;
    branch = null;
    operation = null;
    _openAttempt = null;
    busy = false;
    error = null;
    notifyListeners();
  }

  void changeBranch() {
    _generation++;
    branch = null;
    operation = null;
    _openAttempt = null;
    busy = false;
    error = null;
    notifyListeners();
  }

  void signOut() {
    _generation++;
    _gateway.clearSession();
    person = null;
    company = null;
    access = null;
    branch = null;
    operation = null;
    _openAttempt = null;
    busy = false;
    error = null;
    notifyListeners();
  }

  String _message(Object failure) => failure is ApiFailure
      ? failure.message
      : 'Não foi possível conectar à central. Tente novamente.';
  @override
  void dispose() {
    _generation++;
    _gateway.clearSession();
    super.dispose();
  }
}
