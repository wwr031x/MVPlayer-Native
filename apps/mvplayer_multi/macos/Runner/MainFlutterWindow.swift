import Cocoa
import FlutterMacOS
import just_audio

class MainFlutterWindow: NSWindow {
  private var eqChannel: FlutterMethodChannel?

  override func awakeFromNib() {
    let flutterViewController = FlutterViewController()
    let windowFrame = self.frame
    self.contentViewController = flutterViewController
    self.setFrame(windowFrame, display: true)

    RegisterGeneratedPlugins(registry: flutterViewController)

    let channel = FlutterMethodChannel(
      name: "com.mvplayer/eq",
      binaryMessenger: flutterViewController.engine.binaryMessenger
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

    super.awakeFromNib()
  }
}
