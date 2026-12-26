package br.com.analisedocumentos.analise_documentos

import android.view.WindowManager
import io.flutter.embedding.android.FlutterActivity
import io.flutter.embedding.engine.FlutterEngine
import io.flutter.plugin.common.MethodChannel

class MainActivity : FlutterActivity() {
    override fun configureFlutterEngine(flutterEngine: FlutterEngine) {
        super.configureFlutterEngine(flutterEngine)
        // Modo sigiloso: FLAG_SECURE bloqueia captura e gravação de tela (a imagem sai preta)
        // e esconde o conteúdo na lista de apps recentes.
        MethodChannel(flutterEngine.dartExecutor.binaryMessenger, "analise_documentos/tela").setMethodCallHandler { call, result ->
            when (call.method) {
                "proteger" -> {
                    if (call.arguments == true) {
                        window.addFlags(WindowManager.LayoutParams.FLAG_SECURE)
                    } else {
                        window.clearFlags(WindowManager.LayoutParams.FLAG_SECURE)
                    }
                    result.success("bloqueada")
                }
                else -> result.notImplemented()
            }
        }
    }
}
