import 'package:dio/dio.dart';

/// Erro da API já traduzido para mostrar na tela.
class ApiError implements Exception {
  const ApiError(this.message, {this.status, this.code, this.fieldErrors = const {}});

  final String message;
  final int? status;

  /// Código que a tela pode tratar (ex.: ai_quota_exceeded, ai_not_configured, duplicate).
  final String? code;
  final Map<String, List<String>> fieldErrors;

  bool get isOffline => status == null;

  /// Converte qualquer erro em [ApiError]. Lê o Problem Details (RFC 9457) da API quando houver.
  static ApiError from(Object error) {
    if (error is ApiError) return error;
    if (error is DioException) {
      final response = error.response;
      if (response == null) {
        return const ApiError('Sem conexão com o servidor. Confira a internet e tente de novo.');
      }

      final data = response.data;
      if (data is Map) {
        final fields = <String, List<String>>{};
        final errors = data['errors'];
        if (errors is Map) {
          for (final entry in errors.entries) {
            final list = entry.value;
            if (list is List) fields['${entry.key}'.toLowerCase()] = list.map((e) => '$e').toList();
          }
        }

        final detail = data['detail'] as String?;
        final title = data['title'] as String?;
        final firstField = fields.values.expand((e) => e).firstOrNull;
        return ApiError(
          firstField ?? detail ?? title ?? _byStatus(response.statusCode),
          status: response.statusCode,
          code: data['code'] as String?,
          fieldErrors: fields,
        );
      }

      return ApiError(_byStatus(response.statusCode), status: response.statusCode);
    }

    return ApiError('Algo deu errado: $error');
  }

  static String _byStatus(int? status) => switch (status) {
        401 => 'Sua sessão terminou. Entre de novo.',
        404 => 'Não encontrado.',
        413 => 'Arquivo grande demais.',
        429 => 'Muitas tentativas. Espere um pouco e tente de novo.',
        final s? when s >= 500 => 'O servidor teve um problema. Tente de novo em instantes.',
        _ => 'Não foi possível concluir.',
      };

  @override
  String toString() => message;
}
