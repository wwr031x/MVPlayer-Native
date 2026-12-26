package com.mvplayer.mvplayer

import com.ryanheise.audioservice.AudioServiceActivity
import io.flutter.embedding.engine.FlutterEngine
import io.flutter.plugin.common.MethodChannel

class MainActivity : AudioServiceActivity() {
    private var eqController: EqController? = null

    override fun configureFlutterEngine(flutterEngine: FlutterEngine) {
        super.configureFlutterEngine(flutterEngine)
        val controller = EqController()
        eqController = controller
        MethodChannel(flutterEngine.dartExecutor.binaryMessenger, "com.mvplayer/eq")
            .setMethodCallHandler { call, result ->
                if (call.method == "apply") {
                    val enabled = call.argument<Boolean>("enabled") ?: false
                    val gains = call.argument<List<Number>>("gains") ?: emptyList<Number>()
                    val sessionId = call.argument<Int>("sessionId") ?: 0
                    try {
                        result.success(controller.apply(enabled, gains, sessionId))
                    } catch (e: Throwable) {
                        result.success(
                            mapOf(
                                "supported" to false,
                                "engine" to "",
                                "message" to "EQ 应用失败：${e.message ?: "未知错误"}"
                            )
                        )
                    }
                } else {
                    result.notImplemented()
                }
            }
    }

    override fun onDestroy() {
        eqController?.release()
        eqController = null
        super.onDestroy()
    }
}