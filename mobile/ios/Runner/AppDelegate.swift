import Flutter
import UIKit

@main
@objc class AppDelegate: FlutterAppDelegate, FlutterImplicitEngineDelegate {
  override func application(
    _ application: UIApplication,
    didFinishLaunchingWithOptions launchOptions: [UIApplication.LaunchOptionsKey: Any]?
  ) -> Bool {
    return super.application(application, didFinishLaunchingWithOptions: launchOptions)
  }

  func didInitializeImplicitFlutterEngine(_ engineBridge: FlutterImplicitEngineBridge) {
    GeneratedPluginRegistrant.register(with: engineBridge.pluginRegistry)
    if let registrar = engineBridge.pluginRegistry.registrar(forPlugin: "ScreenGuard") {
      ScreenGuard.register(with: registrar)
    }
  }
}


/// Modo sigiloso no iPhone: o iOS não deixa bloquear captura de tela; o app só detecta.
/// Avisa o Flutter quando uma captura é feita e quando a gravação ou espelhamento da tela começa ou termina.
final class ScreenGuard: NSObject, FlutterStreamHandler {
  private var sink: FlutterEventSink?
  private var observers: [NSObjectProtocol] = []

  static func register(with registrar: FlutterPluginRegistrar) {
    let guardInstance = ScreenGuard()
    let methods = FlutterMethodChannel(name: "analise_documentos/tela", binaryMessenger: registrar.messenger())
    methods.setMethodCallHandler { call, result in
      if call.method == "proteger" {
        result("detectada")
      } else {
        result(FlutterMethodNotImplemented)
      }
    }

    let events = FlutterEventChannel(name: "analise_documentos/tela/eventos", binaryMessenger: registrar.messenger())
    events.setStreamHandler(guardInstance)
    objc_setAssociatedObject(registrar, "ScreenGuard", guardInstance, .OBJC_ASSOCIATION_RETAIN)
  }

  func onListen(withArguments arguments: Any?, eventSink events: @escaping FlutterEventSink) -> FlutterError? {
    sink = events
    let center = NotificationCenter.default
    observers.append(center.addObserver(forName: UIApplication.userDidTakeScreenshotNotification, object: nil, queue: .main) { [weak self] _ in
      self?.sink?("captura")
    })
    observers.append(center.addObserver(forName: UIScreen.capturedDidChangeNotification, object: nil, queue: .main) { [weak self] _ in
      self?.sink?(UIScreen.main.isCaptured ? "gravando" : "parou")
    })
    if UIScreen.main.isCaptured {
      events("gravando")
    }
    return nil
  }

  func onCancel(withArguments arguments: Any?) -> FlutterError? {
    observers.forEach { NotificationCenter.default.removeObserver($0) }
    observers.removeAll()
    sink = nil
    return nil
  }
}
