import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:signalr_netcore/signalr_client.dart';

import '../providers.dart';

/// Evento do canal em tempo real (SignalR em /api/hubs/documents). O servidor só envia para o dono.
class HubEvent {
  const HubEvent(this.name, this.data);

  /// documentProgress, documentInsights, analysisProgress ou studyProgress.
  final String name;
  final Map<String, Object?> data;

  String? get documentId => data['documentId'] as String?;
}

/// Conecta ao hub com o access token do app (na query, porque o WebSocket não leva cabeçalho)
/// e reconecta sozinho. As telas escutam [events]; se o canal cair, elas também atualizam
/// ao puxar a lista para baixo.
class DocumentsHub {
  DocumentsHub(this._url, this._token);

  final String _url;
  final Future<String?> Function() _token;
  final _events = StreamController<HubEvent>.broadcast();
  HubConnection? _connection;
  bool _stopped = false;

  static const methods = ['documentProgress', 'documentInsights', 'analysisProgress', 'studyProgress'];

  Stream<HubEvent> get events => _events.stream;

  Future<void> start() async {
    _stopped = false;
    final connection = HubConnectionBuilder()
        .withUrl('$_url/api/hubs/documents', options: HttpConnectionOptions(accessTokenFactory: () async => await _token() ?? ''))
        .withAutomaticReconnect(retryDelays: [0, 2000, 5000, 10000, 20000, 30000])
        .build();
    for (final method in methods) {
      connection.on(method, (args) {
        final first = args?.firstOrNull;
        if (first is Map) _events.add(HubEvent(method, first.cast<String, Object?>()));
      });
    }

    connection.onreconnected(({connectionId}) => _events.add(const HubEvent('reconnected', {})));
    _connection = connection;
    await _connect(0);
  }

  Future<void> _connect(int attempt) async {
    if (_stopped || _connection == null) return;
    try {
      await _connection!.start();
    } catch (_) {
      // A API pode estar reiniciando ou sem internet: tenta de novo com espera crescente.
      final delay = Duration(milliseconds: (2000 * (1 << attempt.clamp(0, 4))).clamp(2000, 30000));
      Timer(delay, () {
        if (_connection?.state == HubConnectionState.Disconnected) unawaited(_connect(attempt + 1));
      });
    }
  }

  Future<void> stop() async {
    _stopped = true;
    try {
      await _connection?.stop();
    } catch (_) {}
    _connection = null;
  }

  void dispose() {
    unawaited(stop());
    _events.close();
  }
}

/// Um canal por sessão. Começa quando alguém escuta e para ao sair da conta.
final documentsHubProvider = Provider<DocumentsHub>((ref) {
  final session = ref.watch(sessionProvider);
  final hub = DocumentsHub(ref.watch(apiUrlProvider), session.accessToken);
  unawaited(hub.start());
  ref.onDispose(hub.dispose);
  return hub;
});

final hubEventsProvider = StreamProvider<HubEvent>((ref) => ref.watch(documentsHubProvider).events);
