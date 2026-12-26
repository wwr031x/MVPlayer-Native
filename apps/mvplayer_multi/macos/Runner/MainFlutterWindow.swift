import Cocoa
import FlutterMacOS
import just_audio
import CoreAudio
import AudioToolbox
import MediaPlayer
import Darwin

/// 接收 Dart 侧 `PlatformServices.events` 订阅，向 Flutter 发送原生事件：
/// `{"event": "sleep" | "wake" | "deviceChanged" | "fullscreen", "data": ...}`。
private final class PlatformEventBridge: NSObject, FlutterStreamHandler {
  private var sink: FlutterEventSink?
  private var pending: [(String, Any?)] = []

  func onListen(withArguments arguments: Any?, eventSink events: @escaping FlutterEventSink) -> FlutterError? {
    sink = events
    // 补发首帧监听建立之前发生的事件（启动阶段设备变化 / 全屏状态等）。
    let queued = pending
    pending.removeAll()
    for item in queued {
      send(item.0, data: item.1)
    }
    return nil
  }

  func onCancel(withArguments arguments: Any?) -> FlutterError? {
    sink = nil
    return nil
  }

  func send(_ event: String, data: Any? = nil) {
    guard let sink = sink else {
      if pending.count < 32 {
        pending.append((event, data))
      }
      return
    }
    DispatchQueue.main.async {
      var payload: [String: Any] = ["event": event]
      if let data = data { payload["data"] = data }
      sink(payload)
    }
  }
}

class MainFlutterWindow: NSWindow {
  private var eqChannel: FlutterMethodChannel?
  private var platformChannel: FlutterMethodChannel?
  private var eventChannel: FlutterEventChannel?
  private let eventBridge = PlatformEventBridge()

  // 桌面歌词悬浮窗
  private var lyricPanel: NSPanel?
  private var lyricLabel: NSTextField?
  private var lyricSubLabel: NSTextField?
  private var lyricPanelMovedByUser = false
  private var lyricPanelConfigured = false

  // CoreAudio 监听去抖
  private var deviceChangeWorkItem: DispatchWorkItem?
  private var audioListenersInstalled = false

  // 全屏状态
  private var fullscreenActive = false
  private var observersInstalled = false

  override func awakeFromNib() {
    let flutterViewController = FlutterViewController()
    self.contentViewController = flutterViewController

    configureWindow()
    RegisterGeneratedPlugins(registry: flutterViewController)

    let messenger = flutterViewController.engine.binaryMessenger

    // 10 段均衡器：MTAudioProcessingTap 由 just_audio 插件在 AVPlayerItem ready 时挂载。
    let eq = FlutterMethodChannel(name: "com.mvplayer/eq", binaryMessenger: messenger)
    eq.setMethodCallHandler { call, result in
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
        "message": enabled ? "MTAudioProcessingTap 10 段已生效" : "均衡器已关闭",
      ])
    }
    eqChannel = eq

    // 平台能力通道
    let platform = FlutterMethodChannel(name: "com.mvplayer/platform", binaryMessenger: messenger)
    platform.setMethodCallHandler { [weak self] call, result in
      guard let self = self else {
        result(nil)
        return
      }
      self.handlePlatformCall(call, result: result)
    }
    platformChannel = platform

    let events = FlutterEventChannel(name: "com.mvplayer/platform_events", binaryMessenger: messenger)
    events.setStreamHandler(eventBridge)
    eventChannel = events

    installSystemObservers()
    installAudioListeners()

    super.awakeFromNib()
  }

  // MARK: - 窗口配置

  private func configureWindow() {
    self.title = "MVPlayer Native"
    self.minSize = NSSize(width: 960, height: 640)
    let target = NSSize(width: 1180, height: 760)
    if let screen = NSScreen.main {
      let visible = screen.visibleFrame
      let w = min(target.width, visible.width - 40)
      let h = min(target.height, visible.height - 40)
      let x = visible.midX - w / 2
      let y = visible.midY - h / 2
      self.setFrame(NSRect(x: x, y: y, width: w, height: h), display: true)
    } else {
      self.setContentSize(target)
      self.center()
    }
    self.styleMask.insert(.resizable)
    self.styleMask.insert(.miniaturizable)
    self.styleMask.insert(.closable)
    self.collectionBehavior.insert(.fullScreenPrimary)
    self.isReleasedWhenClosed = false
  }

  private func installSystemObservers() {
    guard !observersInstalled else { return }
    observersInstalled = true
    let nc = NotificationCenter.default
    let workspace = NSWorkspace.shared.notificationCenter

    workspace.addObserver(
      self,
      selector: #selector(handleWillSleep),
      name: NSWorkspace.willSleepNotification,
      object: nil
    )
    workspace.addObserver(
      self,
      selector: #selector(handleDidWake),
      name: NSWorkspace.didWakeNotification,
      object: nil
    )
    workspace.addObserver(
      self,
      selector: #selector(handleDidWake),
      name: NSWorkspace.screensDidWakeNotification,
      object: nil
    )
    nc.addObserver(
      self,
      selector: #selector(handleDidEnterFullScreen),
      name: NSWindow.didEnterFullScreenNotification,
      object: self
    )
    nc.addObserver(
      self,
      selector: #selector(handleDidExitFullScreen),
      name: NSWindow.didExitFullScreenNotification,
      object: self
    )
  }

  @objc private func handleWillSleep() {
    eventBridge.send("sleep")
  }

  @objc private func handleDidWake() {
    eventBridge.send("wake")
  }

  @objc private func handleDidEnterFullScreen() {
    fullscreenActive = true
    eventBridge.send("fullscreen", data: true)
  }

  @objc private func handleDidExitFullScreen() {
    fullscreenActive = false
    eventBridge.send("fullscreen", data: false)
  }

  // MARK: - 平台通道

  private func handlePlatformCall(_ call: FlutterMethodCall, result: @escaping FlutterResult) {
    let args = call.arguments as? [String: Any] ?? [:]
    switch call.method {
    case "toggleFullscreen":
      toggleFullscreen()
      result(fullscreenActive)
    case "setFullscreen":
      let want = args["value"] as? Bool ?? false
      setFullscreen(want)
      result(fullscreenActive)
    case "getFullscreen":
      result(fullscreenActive)
    case "setWindowTitle":
      let title = args["title"] as? String ?? "MVPlayer Native"
      self.title = title
      result(nil)
    case "setMinSize":
      let w = (args["width"] as? NSNumber)?.doubleValue ?? 960
      let h = (args["height"] as? NSNumber)?.doubleValue ?? 640
      self.minSize = NSSize(width: max(480, w), height: max(360, h))
      result(nil)
    case "getSystemInfo":
      result(systemInfo())
    case "listAudioDevices":
      result(listOutputDevices())
    case "setAudioDevice":
      let id = args["id"] as? String ?? ""
      result(setDefaultOutputDevice(id))
    case "openPath":
      let path = args["path"] as? String ?? ""
      result(openPath(path))
    case "openUrl":
      let raw = args["url"] as? String ?? ""
      result(openUrl(raw))
    case "setDesktopLyric":
      updateDesktopLyric(args)
      result(nil)
    case "quitApp":
      DispatchQueue.main.async {
        NSApp.terminate(nil)
      }
      result(nil)
    case "memoryMb":
      result(memoryFootprintMB())
    case "setMediaKeys":
      let enabled = args["enabled"] as? Bool ?? true
      setMediaKeys(enabled)
      result(nil)
    default:
      result(FlutterMethodNotImplemented)
    }
  }

  private func toggleFullscreen() {
    setFullscreen(!fullscreenActive)
  }

  /// 立即同步对外状态并触发系统全屏切换。
  /// `NSWindow.toggleFullScreen` 的进入/退出动画是异步的，之前同步返回旧的
  /// `fullscreenActive` 会让 Dart 侧误判全屏失败（UI 图标/提示与实际相反）。
  private func setFullscreen(_ want: Bool) {
    if want == fullscreenActive {
      return
    }
    fullscreenActive = want
    eventBridge.send("fullscreen", data: want)
    let isFull = self.styleMask.contains(.fullScreen)
    if want != isFull {
      self.toggleFullScreen(nil)
    }
  }

  // MARK: - 系统信息

  private func sysctlString(_ name: String) -> String {
    var size = 0
    guard sysctlbyname(name, nil, &size, nil, 0) == 0, size > 0 else { return "" }
    var buffer = [CChar](repeating: 0, count: size)
    guard sysctlbyname(name, &buffer, &size, nil, 0) == 0 else { return "" }
    return String(cString: buffer)
  }

  private func memoryFootprintMB() -> Double {
    var info = task_vm_info_data_t()
    var count = mach_msg_type_number_t(
      MemoryLayout<task_vm_info_data_t>.size / MemoryLayout<natural_t>.size
    )
    let kerr: kern_return_t = withUnsafeMutablePointer(to: &info) { ptr in
      ptr.withMemoryRebound(to: integer_t.self, capacity: Int(count)) { rebound in
        task_info(mach_task_self_, task_flavor_t(TASK_VM_INFO), rebound, &count)
      }
    }
    if kerr == KERN_SUCCESS {
      return Double(info.phys_footprint) / 1048576.0
    }
    return 0
  }

  private func systemInfo() -> [String: Any] {
    let os = ProcessInfo.processInfo.operatingSystemVersion
    let osString = "macOS \(os.majorVersion).\(os.minorVersion).\(os.patchVersion)"
    var model = sysctlString("hw.model")
    if model.isEmpty { model = "Mac" }
    #if arch(arm64)
    let arch = "arm64"
    #else
    let arch = "x86_64"
    #endif
    let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? ""
    let build = Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? ""
    var screenInfo: [String: Any] = [:]
    if let screen = NSScreen.main {
      screenInfo = [
        "width": Int(screen.frame.width),
        "height": Int(screen.frame.height),
        "scale": screen.backingScaleFactor,
      ]
    }
    return [
      "osVersion": osString,
      "model": model,
      "arch": arch,
      "memoryMb": memoryFootprintMB(),
      "appVersion": version,
      "appBuild": build,
      "cpuCount": ProcessInfo.processInfo.processorCount,
      "screen": screenInfo,
    ]
  }

  // MARK: - CoreAudio 输出设备

  private func getDeviceIDs() -> [AudioDeviceID] {
    var addr = AudioObjectPropertyAddress(
      mSelector: kAudioHardwarePropertyDevices,
      mScope: kAudioObjectPropertyScopeGlobal,
      mElement: AudioObjectPropertyElement(0)
    )
    let systemObject = AudioObjectID(kAudioObjectSystemObject)
    var size: UInt32 = 0
    guard AudioObjectGetPropertyDataSize(systemObject, &addr, 0, nil, &size) == noErr, size > 0 else {
      return []
    }
    let count = Int(size) / MemoryLayout<AudioDeviceID>.size
    var ids = [AudioDeviceID](repeating: 0, count: count)
    guard AudioObjectGetPropertyData(systemObject, &addr, 0, nil, &size, &ids) == noErr else {
      return []
    }
    return ids
  }

  private func deviceOutputChannelCount(_ device: AudioDeviceID) -> Int {
    var configAddr = AudioObjectPropertyAddress(
      mSelector: kAudioDevicePropertyStreamConfiguration,
      mScope: kAudioDevicePropertyScopeOutput,
      mElement: AudioObjectPropertyElement(0)
    )
    var cfgSize: UInt32 = 0
    guard AudioObjectGetPropertyDataSize(device, &configAddr, 0, nil, &cfgSize) == noErr, cfgSize > 0 else {
      return 0
    }
    let raw = UnsafeMutableRawPointer.allocate(
      byteCount: Int(cfgSize),
      alignment: MemoryLayout<AudioBufferList>.alignment
    )
    defer { raw.deallocate() }
    guard AudioObjectGetPropertyData(device, &configAddr, 0, nil, &cfgSize, raw) == noErr else { return 0 }
    let list = raw.assumingMemoryBound(to: AudioBufferList.self)
    let buffers = UnsafeMutableAudioBufferListPointer(list)
    var channels = 0
    for buf in buffers {
      channels += Int(buf.mNumberChannels)
    }
    return channels
  }

  private func deviceUID(_ device: AudioDeviceID) -> String {
    var addr = AudioObjectPropertyAddress(
      mSelector: kAudioDevicePropertyDeviceUID,
      mScope: kAudioObjectPropertyScopeGlobal,
      mElement: AudioObjectPropertyElement(0)
    )
    var uid: Unmanaged<CFString>?
    var size = UInt32(MemoryLayout<Unmanaged<CFString>?>.size)
    let status = AudioObjectGetPropertyData(device, &addr, 0, nil, &size, &uid)
    if status == noErr, let value = uid?.takeRetainedValue() {
      return value as String
    }
    return String(device)
  }

  private func deviceName(_ device: AudioDeviceID) -> String {
    var addr = AudioObjectPropertyAddress(
      mSelector: kAudioDevicePropertyDeviceNameCFString,
      mScope: kAudioObjectPropertyScopeGlobal,
      mElement: AudioObjectPropertyElement(0)
    )
    var name: Unmanaged<CFString>?
    var size = UInt32(MemoryLayout<Unmanaged<CFString>?>.size)
    let status = AudioObjectGetPropertyData(device, &addr, 0, nil, &size, &name)
    if status == noErr, let value = name?.takeRetainedValue() {
      let str = value as String
      if !str.isEmpty { return str }
    }
    return "音频输出设备"
  }

  private func defaultOutputDeviceID() -> AudioDeviceID {
    var addr = AudioObjectPropertyAddress(
      mSelector: kAudioHardwarePropertyDefaultOutputDevice,
      mScope: kAudioObjectPropertyScopeGlobal,
      mElement: AudioObjectPropertyElement(0)
    )
    var device = AudioDeviceID(0)
    var size = UInt32(MemoryLayout<AudioDeviceID>.size)
    let status = AudioObjectGetPropertyData(
      AudioObjectID(kAudioObjectSystemObject), &addr, 0, nil, &size, &device
    )
    return status == noErr ? device : 0
  }

  private func listOutputDevices() -> [[String: Any]] {
    let defaultID = defaultOutputDeviceID()
    var out: [[String: Any]] = []
    for dev in getDeviceIDs() {
      guard deviceOutputChannelCount(dev) > 0 else { continue }
      let uid = deviceUID(dev)
      let name = deviceName(dev)
      out.append([
        "id": uid,
        "name": name,
        "isDefault": dev == defaultID,
      ])
    }
    // 默认设备排在最前，方便设置页直接显示。
    out.sort { a, b in
      let ad = a["isDefault"] as? Bool ?? false
      let bd = b["isDefault"] as? Bool ?? false
      if ad != bd { return ad }
      return (a["name"] as? String ?? "") < (b["name"] as? String ?? "")
    }
    return out
  }

  private func setDefaultOutputDevice(_ id: String) -> Bool {
    guard !id.isEmpty else { return false }
    let devices = getDeviceIDs()
    var target = AudioDeviceID(0)
    for dev in devices {
      if deviceUID(dev) == id || String(dev) == id {
        target = dev
        break
      }
    }
    guard target != 0 else { return false }
    var addr = AudioObjectPropertyAddress(
      mSelector: kAudioHardwarePropertyDefaultOutputDevice,
      mScope: kAudioObjectPropertyScopeGlobal,
      mElement: AudioObjectPropertyElement(0)
    )
    var dev = target
    let size = UInt32(MemoryLayout<AudioDeviceID>.size)
    let status = AudioObjectSetPropertyData(
      AudioObjectID(kAudioObjectSystemObject), &addr, 0, nil, size, &dev
    )
    if status == noErr {
      scheduleDeviceChanged()
      return true
    }
    return false
  }

  private func installAudioListeners() {
    guard !audioListenersInstalled else { return }
    audioListenersInstalled = true
    let systemObject = AudioObjectID(kAudioObjectSystemObject)

    var defaultAddr = AudioObjectPropertyAddress(
      mSelector: kAudioHardwarePropertyDefaultOutputDevice,
      mScope: kAudioObjectPropertyScopeGlobal,
      mElement: AudioObjectPropertyElement(0)
    )
    AudioObjectAddPropertyListenerBlock(systemObject, &defaultAddr, DispatchQueue.main) { [weak self] _, _ in
      self?.scheduleDeviceChanged()
    }

    var devicesAddr = AudioObjectPropertyAddress(
      mSelector: kAudioHardwarePropertyDevices,
      mScope: kAudioObjectPropertyScopeGlobal,
      mElement: AudioObjectPropertyElement(0)
    )
    AudioObjectAddPropertyListenerBlock(systemObject, &devicesAddr, DispatchQueue.main) { [weak self] _, _ in
      self?.scheduleDeviceChanged()
    }
  }

  private func scheduleDeviceChanged() {
    deviceChangeWorkItem?.cancel()
    let item = DispatchWorkItem { [weak self] in
      self?.eventBridge.send("deviceChanged")
    }
    deviceChangeWorkItem = item
    DispatchQueue.main.asyncAfter(deadline: .now() + 0.35, execute: item)
  }

  // MARK: - 打开路径 / 链接

  private func openPath(_ path: String) -> Bool {
    guard !path.isEmpty else { return false }
    let url = URL(fileURLWithPath: path)
    if FileManager.default.fileExists(atPath: path) {
      return NSWorkspace.shared.open(url)
    }
    return false
  }

  private func openUrl(_ raw: String) -> Bool {
    let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
    guard let url = URL(string: trimmed), let scheme = url.scheme?.lowercased(),
          scheme == "http" || scheme == "https" || scheme == "mailto" else {
      return false
    }
    return NSWorkspace.shared.open(url)
  }

  // MARK: - 全局媒体键（与 audio_service 共用 MPRemoteCommandCenter 开关）

  private func setMediaKeys(_ enabled: Bool) {
    let center = MPRemoteCommandCenter.shared()
    center.playCommand.isEnabled = enabled
    center.pauseCommand.isEnabled = enabled
    center.togglePlayPauseCommand.isEnabled = enabled
    center.nextTrackCommand.isEnabled = enabled
    center.previousTrackCommand.isEnabled = enabled
  }

  // MARK: - 桌面歌词悬浮窗

  private func updateDesktopLyric(_ args: [String: Any]) {
    let visible = args["visible"] as? Bool ?? false
    if !visible {
      lyricPanel?.orderOut(nil)
      return
    }
    let text = args["text"] as? String ?? ""
    let translation = args["translation"] as? String ?? ""
    let argb = (args["accentArgb"] as? NSNumber)?.intValue ?? Int(0xFFFFFFFF)
    let fontPx = (args["fontPx"] as? NSNumber)?.doubleValue ?? 30.0

    let panel = ensureLyricPanel()
    let accent = nsColor(fromArgb: argb)
    lyricLabel?.stringValue = text.isEmpty ? "MVPlayer" : text
    lyricSubLabel?.stringValue = translation
    lyricLabel?.textColor = accent
    lyricLabel?.font = NSFont.systemFont(ofSize: CGFloat(max(18, min(48, fontPx))), weight: .bold)
    lyricSubLabel?.font = NSFont.systemFont(ofSize: CGFloat(max(13, min(32, fontPx * 0.62))), weight: .medium)
    lyricSubLabel?.isHidden = translation.isEmpty
    layoutLyricPanel(text: lyricLabel?.stringValue ?? "", translation: translation, fontPx: fontPx)
    if !lyricPanelConfigured || !lyricPanelMovedByUser {
      positionLyricPanelAtDefault()
    }
    lyricPanelConfigured = true
    panel.orderFrontRegardless()
  }

  private func nsColor(fromArgb raw: Int) -> NSColor {
    let a = CGFloat((raw >> 24) & 0xFF) / 255.0
    let r = CGFloat((raw >> 16) & 0xFF) / 255.0
    let g = CGFloat((raw >> 8) & 0xFF) / 255.0
    let b = CGFloat(raw & 0xFF) / 255.0
    return NSColor(calibratedRed: r, green: g, blue: b, alpha: max(0.2, a))
  }

  private func ensureLyricPanel() -> NSPanel {
    if let existing = lyricPanel { return existing }
    let panel = NSPanel(
      contentRect: NSRect(x: 0, y: 0, width: 520, height: 88),
      styleMask: [.borderless, .nonactivatingPanel],
      backing: .buffered,
      defer: false
    )
    panel.level = .floating
    panel.isOpaque = false
    panel.backgroundColor = .clear
    panel.hasShadow = true
    panel.hidesOnDeactivate = false
    panel.isMovableByWindowBackground = true
    panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
    panel.ignoresMouseEvents = false
    panel.isReleasedWhenClosed = false

    let container = NSView(frame: NSRect(x: 0, y: 0, width: 520, height: 88))
    container.wantsLayer = true
    container.layer?.cornerRadius = 20
    container.layer?.backgroundColor = NSColor(calibratedRed: 0.05, green: 0.06, blue: 0.08, alpha: 0.72).cgColor
    container.layer?.borderWidth = 1
    container.layer?.borderColor = NSColor(calibratedWhite: 1, alpha: 0.16).cgColor

    let main = NSTextField(labelWithString: "")
    main.alignment = .center
    main.drawsBackground = false
    main.isBezeled = false
    main.isEditable = false
    main.isSelectable = false
    main.lineBreakMode = .byTruncatingTail
    main.maximumNumberOfLines = 1
    container.addSubview(main)

    let sub = NSTextField(labelWithString: "")
    sub.alignment = .center
    sub.drawsBackground = false
    sub.isBezeled = false
    sub.isEditable = false
    sub.isSelectable = false
    sub.textColor = NSColor(calibratedWhite: 0.85, alpha: 0.95)
    sub.lineBreakMode = .byTruncatingTail
    sub.maximumNumberOfLines = 1
    container.addSubview(sub)

    panel.contentView = container
    lyricPanel = panel
    lyricLabel = main
    lyricSubLabel = sub

    NotificationCenter.default.addObserver(
      self,
      selector: #selector(handleLyricPanelMoved),
      name: NSWindow.didMoveNotification,
      object: panel
    )
    return panel
  }

  @objc private func handleLyricPanelMoved() {
    // 用户拖动后记住位置，不再自动吸附到底部居中。
    if let panel = lyricPanel, panel.isVisible {
      lyricPanelMovedByUser = true
    }
  }

  private func layoutLyricPanel(text: String, translation: String, fontPx: Double) {
    guard let panel = lyricPanel, let container = panel.contentView,
          let main = lyricLabel, let sub = lyricSubLabel else { return }
    let maxWidth: CGFloat = 860
    let minWidth: CGFloat = 360
    let mainFont = main.font ?? NSFont.systemFont(ofSize: CGFloat(fontPx), weight: .bold)
    let subFont = sub.font ?? NSFont.systemFont(ofSize: CGFloat(fontPx * 0.62), weight: .medium)
    let w1 = (text as NSString).size(withAttributes: [.font: mainFont]).width
    let w2 = (translation as NSString).size(withAttributes: [.font: subFont]).width
    let width = min(maxWidth, max(minWidth, max(w1, w2) + 64))
    let hasSub = !translation.isEmpty
    let height: CGFloat = hasSub ? 96 : 66
    let topInset: CGFloat = 12
    let mainHeight: CGFloat = CGFloat(fontPx) * 1.35
    let subHeight: CGFloat = hasSub ? CGFloat(fontPx * 0.62) * 1.5 : 0

    var frame = panel.frame
    frame.size = NSSize(width: width, height: height)
    panel.setFrame(frame, display: true)

    main.frame = NSRect(
      x: 18,
      y: height - topInset - mainHeight,
      width: width - 36,
      height: mainHeight
    )
    if hasSub {
      sub.frame = NSRect(
        x: 18,
        y: height - topInset - mainHeight - subHeight + 2,
        width: width - 36,
        height: subHeight
      )
    }
    container.layer?.cornerRadius = 20
  }

  private func positionLyricPanelAtDefault() {
    guard let panel = lyricPanel else { return }
    let screen = NSScreen.main ?? NSScreen.screens.first
    let visible = screen?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
    let size = panel.frame.size
    let x = visible.midX - size.width / 2
    let y = visible.minY + 132
    panel.setFrame(NSRect(x: x, y: y, width: size.width, height: size.height), display: true)
  }
}
