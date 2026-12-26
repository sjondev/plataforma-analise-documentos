import 'dart:convert';

import 'package:dio/dio.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/errors/api_error.dart';

sealed class ChatEvent {
  const ChatEvent();
}

/// Trechos encontrados no documento, numerados [1], [2]...
class ChatSources extends ChatEvent {
  const ChatSources(this.sources, {required this.semanticSearchAvailable});
  final List<Citation> sources;
  final bool semanticSearchAvailable;
}

/// Pedaço da resposta conforme a IA escreve.
class ChatDelta extends ChatEvent {
  const ChatDelta(this.text);
  final String text;
}

/// A resposta foi interrompida (ex.: provedor de IA fora do ar).
class ChatFailure extends ChatEvent {
  const ChatFailure(this.message, {this.code});
  final String message;
  final String? code;
}

/// A mensagem salva, com as referências usadas.
class ChatDone extends ChatEvent {
  const ChatDone(this.message);
  final ChatMessageResponse message;
}

/// Separa os eventos de um texto Server-Sent Events. Devolve os eventos completos e o resto
/// (evento ainda chegando). Mesma regra do app web (frontend/src/features/ai/api.ts).
({List<ChatEvent> events, String rest}) parseSse(String buffer) {
  final events = <ChatEvent>[];
  final blocks = buffer.replaceAll('\r\n', '\n').split('\n\n');
  final rest = blocks.removeLast();
  for (final block in blocks) {
    var name = 'message';
    final data = <String>[];
    for (final line in block.split('\n')) {
      if (line.startsWith('event:')) {
        name = line.substring(6).trim();
      } else if (line.startsWith('data:')) {
        data.add(line.substring(5).trimLeft());
      }
    }

    if (data.isEmpty) continue;
    try {
      final json = jsonDecode(data.join('\n')) as Map<String, Object?>;
      final event = switch (name) {
        'sources' => ChatSources(
          (json['sources'] as List? ?? const []).map((s) => Citation.fromJson(s as Map<String, Object?>)).toList(),
          semanticSearchAvailable: json['semanticSearchAvailable'] as bool? ?? true,
        ),
        'delta' => ChatDelta(json['text'] as String? ?? ''),
        'error' => ChatFailure(json['message'] as String? ?? 'A resposta foi interrompida.', code: json['code'] as String?),
        'done' => ChatDone(ChatMessageResponse.fromJson(json['message']! as Map<String, Object?>)),
        _ => null,
      };
      if (event != null) events.add(event);
    } catch (_) {
      // Evento malformado: ignora em vez de quebrar a conversa.
    }
  }

  return (events: events, rest: rest);
}

/// Envia a pergunta (POST /conversations/{id}/messages) e entrega a resposta em eventos, conforme chega.
/// Erros antes do streaming (cota, IA desligada, documento sem índice) viram [ApiError] com o código.
Stream<ChatEvent> ask(Dio dio, String conversationId, String question, {CancelToken? cancel}) async* {
  final Response<ResponseBody> response;
  try {
    response = await dio.post<ResponseBody>(
      '/api/v1/conversations/$conversationId/messages',
      data: {'question': question},
      cancelToken: cancel,
      options: Options(
        responseType: ResponseType.stream,
        headers: {'Accept': 'text/event-stream'},
        receiveTimeout: const Duration(minutes: 5),
      ),
    );
  } on DioException catch (e) {
    final body = e.response?.data;
    if (body is ResponseBody) {
      // O corpo do erro veio como stream: lê o Problem Details para a mensagem certa.
      final text = await utf8.decodeStream(body.stream);
      try {
        throw ApiError.from(
          DioException(
            requestOptions: e.requestOptions,
            response: Response(requestOptions: e.requestOptions, statusCode: e.response?.statusCode, data: jsonDecode(text)),
          ),
        );
      } on FormatException {
        throw ApiError.from(e);
      }
    }

    throw ApiError.from(e);
  }

  var buffer = '';
  await for (final chunk in response.data!.stream.cast<List<int>>().transform(utf8.decoder)) {
    final parsed = parseSse(buffer + chunk);
    buffer = parsed.rest;
    for (final event in parsed.events) {
      yield event;
    }
  }

  for (final event in parseSse('$buffer\n\n').events) {
    yield event;
  }
}
