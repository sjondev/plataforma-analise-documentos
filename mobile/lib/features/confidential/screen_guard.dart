import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';

/// Proteção da tela no modo sigiloso (código nativo em MainActivity.kt e AppDelegate.swift).
/// Android: bloqueia captura e gravação (FLAG_SECURE). iPhone: o sistema não deixa bloquear; o app só detecta.
class ScreenGuard {
  ScreenGuard({MethodChannel? methods, EventChannel? events})
    : _methods = methods ?? const MethodChannel('analise_documentos/tela'),
      _events = events ?? const EventChannel('analise_documentos/tela/eventos');

  final MethodChannel _methods;
  final EventChannel _events;

  /// Liga ou desliga a proteção. Devolve "bloqueada" (Android), "detectada" (iPhone) ou null (sem suporte,
  /// como na build web de teste).
  Future<String?> protect(bool on) async {
    if (kIsWeb) return null;
    try {
      return await _methods.invokeMethod<String>('proteger', on);
    } on MissingPluginException {
      return null;
    }
  }

  /// Avisos do iPhone: "captura" (print feito), "gravando" e "parou" (gravação ou espelhamento da tela).
  Stream<String> get events {
    if (kIsWeb || defaultTargetPlatform != TargetPlatform.iOS) return const Stream.empty();
    return _events.receiveBroadcastStream().map((e) => '$e').handleError((_) {});
  }
}
