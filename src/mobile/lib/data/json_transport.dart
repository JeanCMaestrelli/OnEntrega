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
  final HttpClient _client;
  final List<Cookie> _cookies = [];
  @override
  void clearCookies() => _cookies.clear();

  @override
  Future<JsonReply> send(
    String method,
    String path, {
    Json? body,
    Map<String, String> headers = const {},
  }) async {
    if (!path.startsWith('/api/v1/') || path.startsWith('//')) {
      throw ArgumentError('Caminho invalido.');
    }
    final uri = _base.resolve(path);
    if (uri.origin != _base.origin) throw ArgumentError('Origem invalida.');
    final request = await _client
        .openUrl(method, uri)
        .timeout(const Duration(seconds: 15));
    request.followRedirects = false;
    request.headers.set(HttpHeaders.acceptHeader, 'application/json');
    headers.forEach(request.headers.set);
    request.cookies.addAll(_cookies);
    if (body != null) {
      request.headers.contentType = ContentType.json;
      request.write(jsonEncode(body));
    }
    final response = await request.close().timeout(const Duration(seconds: 20));
    for (final cookie in response.cookies) {
      if (cookie.name == 'OnEntrega.Antiforgery') {
        _cookies.removeWhere((old) => old.name == cookie.name);
        _cookies.add(cookie);
      }
    }
    final bytes = BytesBuilder(copy: false);
    await for (final chunk in response.timeout(const Duration(seconds: 20))) {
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
}
