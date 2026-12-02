import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../features/document/document_providers.dart';
import 'common.dart';

/// Mostra [child] só se a IA estiver configurada no servidor. Se não estiver (ou o limite do mês
/// acabou), explica o motivo em vez de mostrar um botão que não funciona.
class AiGate extends ConsumerWidget {
  const AiGate({super.key, required this.child});

  final Widget child;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    return ref
        .watch(aiStatusProvider)
        .when(
          loading: () => const Center(child: CircularProgressIndicator()),
          error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(aiStatusProvider)),
          data: (status) {
            if (!status.configured) {
              return EmptyView(
                icon: Icons.smart_toy_outlined,
                title: 'A IA não está disponível',
                message: status.reason ?? 'O servidor está sem chave de IA configurada.',
              );
            }

            if (status.usage.monthlyLimitUsd > 0 && status.usage.spentThisMonthUsd >= status.usage.monthlyLimitUsd) {
              return const EmptyView(
                icon: Icons.hourglass_disabled,
                title: 'Você atingiu o limite mensal de uso de IA',
                message: 'O limite volta no começo do próximo mês.',
              );
            }

            return child;
          },
        );
  }
}
