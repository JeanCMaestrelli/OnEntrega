import 'dart:io';

import 'package:flutter/foundation.dart';
import 'package:geolocator/geolocator.dart';

import '../location_tracker.dart';

class GpsLocationSource implements LocationSource {
  @override
  Future<bool> ready({required bool requestPermission}) async {
    if (!await Geolocator.isLocationServiceEnabled()) return false;
    var permission = await Geolocator.checkPermission();
    if (requestPermission && permission == LocationPermission.denied) {
      permission = await Geolocator.requestPermission();
    }
    return permission == LocationPermission.always ||
        permission == LocationPermission.whileInUse;
  }

  @override
  Stream<DriverFix> fixes() =>
      Geolocator.getPositionStream(
        locationSettings: Platform.isAndroid
            ? AndroidSettings(
                accuracy: LocationAccuracy.high,
                distanceFilter: 0,
                intervalDuration: locationCaptureInterval,
                forceLocationManager:
                    kDebugMode &&
                    const bool.fromEnvironment('LOCATION_SIMULATED'),
                foregroundNotificationConfig:
                    const ForegroundNotificationConfig(
                      notificationTitle: 'OnEntrega · Localização do Turno',
                      notificationText: 'Sua posição está sendo compartilhada com a central durante o turno.',
                      notificationChannelName: 'Localização da Operação',
                      setOngoing: true,
                      enableWakeLock: true,
                      notificationIcon: AndroidResource(
                        name: 'ic_onentrega',
                        defType: 'drawable',
                      ),
                    ),
              )
            : const LocationSettings(
                accuracy: LocationAccuracy.high,
                distanceFilter: 0,
              ),
      ).map(
        (p) => DriverFix(
          p.latitude,
          p.longitude,
          p.accuracy,
          p.timestamp,
          mocked:
              p.isMocked ||
              (kDebugMode && const bool.fromEnvironment('LOCATION_SIMULATED')),
        ),
      );
}
