import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:flutter/foundation.dart';

import 'models.dart';

class JsonReply {
  const JsonReply(this.status, this.body);
  final int status;
  final dynamic body;
}

abstract interface class JsonTransport {
  Future<JsonReply> send(
    String method,
    String path, {
    Json? body,
    Map<String, String> headers = const {},
    Duration timeout = const Duration(seconds: 25),
  });
  void clearCookies();
}

class IoJsonTransport implements JsonTransport {
  IoJsonTransport(this._base, this._client) {
    if (_base.scheme != 'https' ||
        _base.host.isEmpty ||
        _base.userInfo.isNotEmpty ||
        _base.hasQuery ||
        _base.hasFragment ||
        (_base.path.isNotEmpty && _base.path != '/')) {
      throw ArgumentError('API_BASE_URL deve informar uma origem HTTPS.');
    }
  }

  factory IoJsonTransport.fromEnvironment() {
    const configured = String.fromEnvironment('API_BASE_URL');
    const localCertificate = String.fromEnvironment('DEV_CA_BASE64');
    final base = Uri.parse(
      configured.isNotEmpty
          ? configured
          : kDebugMode
          ? 'https://localhost:7241'
          : '',
    );
    final security = SecurityContext(withTrustedRoots: true);
    // Trust the exact development certificate; keep hostname validation enabled.
    if (kDebugMode && localCertificate.isNotEmpty) {
      if (base.host != 'localhost') {
        throw ArgumentError('O certificado local exige localhost.');
      }
      security.setTrustedCertificatesBytes(base64Decode(localCertificate));
    }
    return IoJsonTransport(
      base,
      HttpClient(context: security)
        ..connectionTimeout = const Duration(seconds: 10),
    );
  }

  final Uri _base;
  String get origin => _base.origin;
  final HttpClient _client;
  Future<WebSocket> openLocationSocket(String url, String token) {
    final uri = Uri.parse(url);
    final expected = _base.replace(scheme: 'wss');
    if (uri.scheme != 'wss' || uri.host != expected.host || uri.port != expected.port ||
        uri.userInfo.isNotEmpty || uri.hasFragment || uri.queryParameters.containsKey('access_token') ||
        !RegExp(r'^/api/v1/tenants/[a-fA-F0-9-]+/shifts/[a-fA-F0-9-]+/location-live$').hasMatch(uri.path)) {
      throw ArgumentError('Canal de localização inválido.');
    }
    // Reuse the API's trusted roots and hostname validation, including the exact
    // local development certificate. Never disable certificate validation.
    return WebSocket.connect(uri.toString(), customClient: _LocationSocketClient(_client),
        headers: {HttpHeaders.authorizationHeader: 'Bearer $token'});
  }
  final List<Cookie> _cookies = [];
  @override
  void clearCookies() => _cookies.clear();

  @override
  Future<JsonReply> send(
    String method,
    String path, {
    Json? body,
    Map<String, String> headers = const {},
    Duration timeout = const Duration(seconds: 25),
  }) async {
    if ((!path.startsWith('/api/v1/') && path != '/health/live') ||
        path.startsWith('//')) {
      throw ArgumentError('Caminho invalido.');
    }
    final uri = _base.resolve(path);
    if (uri.origin != _base.origin) throw ArgumentError('Origem invalida.');
    HttpClientRequest? activeRequest;
    var expired = false;
    Future<JsonReply> exchange() async {
      final request = await _client.openUrl(method, uri);
      activeRequest = request;
      if (expired) {
        request.abort();
        throw TimeoutException('Tempo de comunicação excedido.');
      }
      request.followRedirects = false;
      request.headers.set(HttpHeaders.acceptHeader, 'application/json');
      headers.forEach(request.headers.set);
      if (path != '/health/live') request.cookies.addAll(_cookies);
      if (body != null) {
        request.headers.contentType = ContentType.json;
        request.write(jsonEncode(body));
      }
      final response = await request.close();
      for (final cookie in response.cookies) {
        if (path != '/health/live' && cookie.name == 'OnEntrega.Antiforgery') {
          _cookies.removeWhere((old) => old.name == cookie.name);
          _cookies.add(cookie);
        }
      }
      final bytes = BytesBuilder(copy: false);
      await for (final chunk in response) {
        if (bytes.length + chunk.length > 2 * 1024 * 1024) {
          throw const FormatException('Resposta muito grande.');
        }
        bytes.add(chunk);
      }
      final text = utf8.decode(bytes.takeBytes());
      return JsonReply(
        response.statusCode,
        text.isEmpty ? null : jsonDecode(text),
      );
    }

    try {
      return await exchange().timeout(
        timeout,
        onTimeout: () {
          expired = true;
          activeRequest?.abort();
          throw TimeoutException('Tempo de comunicação excedido.', timeout);
        },
      );
    } catch (_) {
      activeRequest?.abort();
      rethrow;
    }
  }
}

// WebSocket.connect uses HttpClient.openUrl for its upgrade. Refuse redirects
// before that request leaves the configured origin, just as the JSON client does.
class _LocationSocketClient implements HttpClient {
  _LocationSocketClient(this.client);
  final HttpClient client;
  @override
  Future<HttpClientRequest> openUrl(String method, Uri url) async {
    final request = await client.openUrl(method, url);
    request.followRedirects = false;
    return request;
  }
  @override
  dynamic noSuchMethod(Invocation invocation) => super.noSuchMethod(invocation);
}
