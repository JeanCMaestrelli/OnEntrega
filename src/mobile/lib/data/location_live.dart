import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:signalr_netcore/signalr_client.dart';

import '../location_tracker.dart';
import 'driver_api.dart';
import 'json_transport.dart';
import 'driver_notice.dart';

class SignalRLocationChannel extends LiveLocationChannel {
  SignalRLocationChannel(this.transport, this.api);
  final IoJsonTransport transport;
  final DriverApi api;
  TrackingScope? _scope;
  HubConnection? _hub;
  Timer? _retry;
  int _revision = 0;
  bool _disposed = false, _connecting = false, _connected = false;
  @override
  bool get connected => _connected;

  bool _current(int revision) =>
      !_disposed && revision == _revision && _scope != null;
  void _changed(bool value) {
    if (_disposed || _connected == value) return;
    _connected = value;
    notifyListeners();
    if (value) {
      onItineraryChanged
          ?.call(); // Reconcile after initial connection/reconnection too.
    }
  }

  @override
  void updateScope(TrackingScope? scope) {
    if (_disposed || scope == _scope) return;
    _scope = scope;
    _revision++;
    _retry?.cancel();
    _retry = null;
    final previous = _hub;
    _hub = null;
    _connecting = false;
    _changed(false);
    if (previous != null) unawaited(_stop(previous));
    if (scope != null) unawaited(_connect(_revision));
  }

  Future<void> _stop(HubConnection hub) async {
    try {
      await hub.stop();
    } catch (_) {
      /* HTTP remains available. */
    }
  }

  void _schedule(int revision) {
    if (!_current(revision) || _retry != null) return;
    _retry = Timer(locationUpdateInterval, () {
      _retry = null;
      if (_current(revision)) unawaited(_connect(revision));
    });
  }

  Future<void> _connect(int revision) async {
    if (!_current(revision) || _connecting || connected) return;
    _connecting = true;
    final scope = _scope!;
    Future<String> token() async {
      if (!_current(revision)) throw StateError('Turno alterado.');
      final value = await api.locationAccessToken();
      if (!_current(revision)) throw StateError('Turno alterado.');
      return value;
    }

    final path =
        '/api/v1/tenants/${scope.companyId}/shifts/${scope.shiftId}/location-live';
    final hub = HubConnectionBuilder()
        .withUrl(
          '${transport.origin}$path',
          options: HttpConnectionOptions(
            transport: _TrustedSocket(transport, token),
            httpClient: _NegotiationClient(transport, path),
            accessTokenFactory: token,
            requestTimeout: 5000,
            logMessageContent: false,
          ),
        )
        .withAutomaticReconnect(retryDelays: [0, 2000, 5000, 10000])
        .build();
    _hub = hub;
    hub.on('DriverNotice', (arguments) {
      if (!_current(revision) || arguments == null || arguments.isEmpty) return;
      final notice = DriverNotice.parse(arguments.first);
      if (notice != null &&
          notice.tenantId == scope.companyId &&
          notice.unitId == scope.branchId &&
          notice.shiftId == scope.shiftId &&
          notice.recipientUserId == scope.userId) {
        onDriverNotice?.call(notice);
      }
    });
    hub.on('ItineraryChanged', (arguments) {
      if (!_current(revision) || arguments == null || arguments.isEmpty) return;
      final value = arguments.first;
      if (value is Map &&
          value['tenantId'] == scope.companyId &&
          value['unitId'] == scope.branchId &&
          value['shiftId'] == scope.shiftId) {
        onItineraryChanged?.call();
      }
    });
    hub.onreconnecting(({error}) {
      if (_current(revision)) _changed(false);
    });
    hub.onreconnected(({connectionId}) {
      if (_current(revision)) _changed(true);
    });
    hub.onclose(({error}) {
      if (!_current(revision) || !identical(_hub, hub)) return;
      _changed(false);
      _schedule(revision);
    });
    try {
      await hub.start()!.timeout(const Duration(seconds: 8));
      if (!_current(revision)) {
        await _stop(hub);
        return;
      }
      _changed(true);
    } catch (_) {
      if (_current(revision)) {
        _changed(false);
        _schedule(revision);
      }
      await _stop(hub);
    } finally {
      if (_current(revision)) _connecting = false;
    }
  }

  @override
  Future<void> send(TrackingScope scope, DriverFix fix) async {
    final hub = _hub, revision = _revision;
    if (scope != _scope || !connected || hub == null) {
      throw StateError('Canal indisponível.');
    }
    try {
      final result = await hub
          .invoke(
            'ReportPosition',
            args: [
              {
                'latitude': fix.latitude,
                'longitude': fix.longitude,
                'accuracy': fix.accuracy,
                'capturedAt': fix.capturedAt.toUtc().toIso8601String(),
                'isMocked': fix.mocked,
              },
            ],
          )
          .timeout(const Duration(seconds: 5));
      if (!_current(revision)) throw StateError('Turno alterado.');
      if (result is! Map ||
          result['accepted'] is! bool ||
          result['retryAfterMilliseconds'] != 0) {
        throw StateError('Posição não confirmada.');
      }
      // accepted=false with no retry delay means this timestamp was already
      // committed (possibly by HTTP after a lost acknowledgement).
    } catch (error) {
      if (!_current(revision)) rethrow;
      if (error.toString().contains('location_access_denied')) {
        throw LocationAccessDenied();
      }
      _changed(false);
      await _stop(hub);
      _schedule(revision);
      rethrow;
    }
  }

  @override
  void dispose() {
    updateScope(null);
    _disposed = true;
    _retry?.cancel();
    super.dispose();
  }
}

// Native WebSockets need the same TLS context as HTTP, rather than the package's
// default global client. Authentication is a header, never a query parameter.
class _TrustedSocket implements ITransport {
  _TrustedSocket(this.transport, this.token);
  final IoJsonTransport transport;
  final Future<String> Function() token;
  WebSocket? _socket;
  StreamSubscription<dynamic>? _subscription;
  int _revision = 0;
  @override
  OnReceive? onReceive;
  @override
  OnClose? onClose;

  @override
  Future<void> connect(String? url, TransferFormat transferFormat) async {
    final revision = ++_revision;
    final access = await token();
    if (revision != _revision) throw StateError('Conexão cancelada.');
    final uri = Uri.parse(url!).replace(scheme: 'wss');
    var expired = false;
    final pending = transport.openLocationSocket(uri.toString(), access);
    unawaited(
      pending.then((socket) {
        if (expired || revision != _revision) unawaited(socket.close());
      }, onError: (_) {}),
    );
    final socket = await pending.timeout(
      const Duration(seconds: 5),
      onTimeout: () {
        expired = true;
        throw TimeoutException('Canal indisponível.');
      },
    );
    if (revision != _revision) {
      await socket.close();
      throw StateError('Conexão cancelada.');
    }
    _socket = socket;
    _subscription = socket.listen(
      (data) => onReceive?.call(data),
      onError: (Object error) {
        if (revision == _revision) {
          unawaited(_close(error: Exception('Conexão interrompida.')));
        }
      },
      onDone: () {
        if (revision == _revision) unawaited(_close());
      },
    );
  }

  @override
  Future<void> send(Object data) async {
    final socket = _socket;
    if (socket == null || socket.readyState != WebSocket.open) {
      throw StateError('Canal indisponível.');
    }
    socket.add(data);
  }

  Future<void> _close({Exception? error}) async {
    _revision++;
    final socket = _socket, subscription = _subscription;
    _socket = null;
    _subscription = null;
    await subscription?.cancel();
    if (socket != null) unawaited(socket.close());
    onClose?.call(error: error);
  }

  @override
  Future<void> stop() => _close();
}

class _NegotiationClient extends SignalRHttpClient {
  _NegotiationClient(this.transport, this.path);
  final IoJsonTransport transport;
  final String path;
  @override
  Future<SignalRHttpResponse> send(SignalRHttpRequest request) async {
    final uri = Uri.parse(request.url!);
    if (uri.origin != transport.origin ||
        uri.path != '$path/negotiate' ||
        request.method != 'POST' ||
        uri.queryParameters.keys.any((key) => key != 'negotiateVersion')) {
      throw StateError('Negociação de localização inválida.');
    }
    final response = await transport.send(
      'POST',
      '${uri.path}?${uri.query}',
      headers: request.headers?.asMap ?? {},
      timeout: const Duration(seconds: 5),
    );
    // Reject redirects even if supplied inside a successful negotiation response.
    if (response.body is Map &&
        ((response.body as Map).containsKey('url') ||
            (response.body as Map).containsKey('accessToken'))) {
      throw StateError('Redirecionamento de localização não permitido.');
    }
    return SignalRHttpResponse(
      response.status,
      content: jsonEncode(response.body),
    );
  }
}
