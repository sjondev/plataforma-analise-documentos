import 'package:intl/intl.dart';

import 'api/generated/api_client.dart';

final _number = NumberFormat.decimalPatternDigits(locale: 'pt_BR', decimalDigits: 1);
final _date = DateFormat("d 'de' MMM 'de' y", 'pt_BR');
final _time = DateFormat('HH:mm', 'pt_BR');

String formatBytes(int size) {
  if (size < 1024) return '$size B';
  if (size < 1024 * 1024) return '${_number.format(size / 1024)} KB';
  return '${_number.format(size / (1024 * 1024))} MB';
}

/// "agora", "há 5 minutos", "ontem" ou a data, como no app web.
String formatWhen(DateTime when, {DateTime? now}) {
  final diff = (now ?? DateTime.now()).difference(when.toLocal());
  if (diff.inSeconds.abs() < 45) return 'agora';
  if (diff.inMinutes < 60) return 'há ${diff.inMinutes} min';
  if (diff.inHours < 24) return 'há ${diff.inHours} h';
  if (diff.inDays == 1) return 'ontem';
  if (diff.inDays < 7) return 'há ${diff.inDays} dias';
  return _date.format(when.toLocal());
}

String formatTime(DateTime when) => _time.format(when.toLocal());

String? pagesLabel(int? count) => count == null || count == 0 ? null : (count == 1 ? '1 página' : '$count páginas');

enum StatusTone { progress, success, danger }

/// Mesmos textos de situação do app web.
({String label, StatusTone tone}) statusInfo(DocumentResponse doc) => switch (doc.status) {
      'Ready' => (label: 'Pronto', tone: StatusTone.success),
      'Failed' => (label: 'Falhou', tone: StatusTone.danger),
      'Processing' => (
          label: switch (doc.stage) {
            'Opening' => 'Abrindo o PDF…',
            'Finishing' => 'Finalizando…',
            _ => 'Lendo páginas… ${doc.progressPercent}%',
          },
          tone: StatusTone.progress
        ),
      _ => (label: 'Na fila', tone: StatusTone.progress),
    };

bool isWorking(DocumentResponse doc) => doc.status != 'Ready' && doc.status != 'Failed';
