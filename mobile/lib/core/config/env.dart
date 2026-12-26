/// Configuração do app, definida na hora do build com --dart-define.
///
/// Exemplo para o emulador Android falando com o Docker do computador:
///   flutter run --dart-define=API_URL=http://10.0.2.2:3000
/// O padrão (10.0.2.2) é o endereço do computador visto de dentro do emulador Android.
abstract final class Env {
  static const apiUrl = String.fromEnvironment('API_URL', defaultValue: 'http://10.0.2.2:3000');
}
