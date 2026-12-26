import Flutter
import UIKit
import just_audio

@main
@objc class AppDelegate: FlutterAppDelegate {
  private var eqChannel: FlutterMethodChannel?

  override func application(
    _ application: UIApplication,
    didFinishLaunchingWithOptions launchOptions: [UIApplication.LaunchOptionsKey: Any]?
  ) -> Bool {
    GeneratedPluginRegistrant.register(with: self)
    if let registrar = self.registrar(forPlugin: "MVEQPlugin") {
      let channel = FlutterMethodChannel(
        name: "com.mvplayer/eq",
        binaryMessenger: registrar.messenger()
      )
      channel.setMethodCallHandler { call, result in
        guard call.method == "apply" else {
          result(FlutterMethodNotImplemented)
          return
        }
        let args = call.arguments as? [String: Any]
        let enabled = args?["enabled"] as? Bool ?? false
        let gains = (args?["gains"] as? [NSNumber]) ?? []
        let ok = MVEQProcessor.shared().applyEnabled(enabled, gains: gains)
        result([
          "supported": ok,
          "engine": "MTAudioProcessingTap 10 段",
          "message": enabled ? "MTAudioProcessingTap 10 段已生效" : "均衡器已关闭"
        ])
      }
      eqChannel = channel
    }
    return super.application(application, didFinishLaunchingWithOptions: launchOptions)
  }
}
