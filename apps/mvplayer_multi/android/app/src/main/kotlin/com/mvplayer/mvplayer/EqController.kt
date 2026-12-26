package com.mvplayer.mvplayer

import android.media.audiofx.DynamicsProcessing
import android.media.audiofx.Equalizer
import android.os.Build
import kotlin.math.abs

/**
 * Android 端 10 段 EQ 控制器：API 28+ 优先使用系统 DynamicsProcessing（10 段 postEq），
 * 更低版本或厂商不支持时回退到系统 Equalizer（按最近中心频率映射）。
 * 效果挂在 just_audio / ExoPlayer 的 AudioSessionId 上，随音频会话变化自动重建。
 */
class EqController {
    private var dynamic: DynamicsProcessing? = null
    private var legacy: Equalizer? = null
    private var currentSession = 0
    private var enabled = false
    private var gains = DoubleArray(10)
    private var supported = true
    private var engineName = ""
    private var message = "均衡器已关闭"

    fun apply(enabled: Boolean, rawGains: List<Number>, sessionId: Int): Map<String, Any> {
        this.enabled = enabled
        val next = DoubleArray(10)
        for (i in 0 until minOf(10, rawGains.size)) {
            next[i] = rawGains[i].toDouble().coerceIn(-12.0, 12.0)
        }
        gains = next

        if (sessionId > 0 && sessionId != currentSession) {
            releaseEffect()
            currentSession = sessionId
        }
        if (currentSession <= 0) {
            return mapOf(
                "supported" to true,
                "engine" to "",
                "message" to if (enabled) "等待音频会话…" else "均衡器已关闭"
            )
        }
        if (dynamic == null && legacy == null) {
            createEffect(currentSession)
        }
        if (dynamic == null && legacy == null) {
            return mapOf("supported" to false, "engine" to "", "message" to message)
        }
        try {
            applyToEffect()
        } catch (e: Throwable) {
            // 某些设备在运行中切会话/切效果会抛异常：释放后尝试重建一次。
            releaseEffect()
            createEffect(currentSession)
            try {
                applyToEffect()
            } catch (e2: Throwable) {
                supported = false
                engineName = ""
                message = "当前设备不支持系统 EQ：${e2.message ?: "未知错误"}"
            }
        }
        return mapOf("supported" to supported, "engine" to engineName, "message" to message)
    }

    private fun preampDb(): Float {
        var maxGain = 0.0
        for (g in gains) if (g > maxGain) maxGain = g
        // 与 Windows / Apple 端一致：按最大提升量的 30% 做输入预衰减。
        return (-(maxGain * 0.3)).toFloat()
    }

    private fun buildEq(): DynamicsProcessing.Eq {
        val eq = DynamicsProcessing.Eq(true, enabled, 10)
        for (i in 0 until 10) {
            eq.setBand(i, DynamicsProcessing.EqBand(true, gains[i].toFloat(), CUTOFFS[i]))
        }
        return eq
    }

    private fun buildConfig(): DynamicsProcessing.Config {
        return DynamicsProcessing.Config.Builder(
            DynamicsProcessing.VARIANT_FAVOR_FREQUENCY_RESOLUTION,
            2,
            false,
            0,
            false,
            0,
            true,
            10,
            false
        )
            .setPostEqAllChannelsTo(buildEq())
            .setInputGainAllChannelsTo(preampDb())
            .build()
    }

    private fun createEffect(session: Int) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
            try {
                val dp = DynamicsProcessing(0, session, buildConfig())
                dp.setEnabled(enabled)
                dynamic = dp
                supported = true
                engineName = "DynamicsProcessing 10 段"
                message = if (enabled) "DynamicsProcessing 10 段已生效" else "均衡器已关闭"
                return
            } catch (e: Throwable) {
                // 回退到旧版 Equalizer
                dynamic = null
            }
        }
        try {
            val eq = Equalizer(0, session)
            eq.enabled = enabled
            legacy = eq
            supported = true
            engineName = "系统均衡器 ${eq.numberOfBands} 段"
            message = if (enabled) {
                "系统均衡器已生效（${eq.numberOfBands} 段，按最近频率映射）"
            } else {
                "均衡器已关闭"
            }
        } catch (e: Throwable) {
            legacy = null
            supported = false
            engineName = ""
            message = "当前设备不支持系统 EQ：${e.message ?: "初始化失败"}"
        }
    }

    private fun applyToEffect() {
        dynamic?.let { dp ->
            dp.setPostEqAllChannelsTo(buildEq())
            dp.setInputGainAllChannelsTo(preampDb())
            dp.setEnabled(enabled)
            supported = true
            message = if (enabled) "DynamicsProcessing 10 段已生效" else "均衡器已关闭"
            return
        }
        legacy?.let { eq ->
            val range = eq.bandLevelRange
            val bands = eq.numberOfBands
            for (b in 0 until bands) {
                val centerHz = eq.getCenterFreq(b.toShort()) / 1000.0
                var nearest = 0
                var best = Double.MAX_VALUE
                for (i in FREQUENCIES.indices) {
                    val d = abs(FREQUENCIES[i] - centerHz)
                    if (d < best) {
                        best = d
                        nearest = i
                    }
                }
                val level = (gains[nearest] * 100.0).toInt()
                    .coerceIn(range[0].toInt(), range[1].toInt())
                eq.setBandLevel(b.toShort(), level.toShort())
            }
            eq.enabled = enabled
            supported = true
            message = if (enabled) {
                "系统均衡器已生效（$bands 段，按最近频率映射）"
            } else {
                "均衡器已关闭"
            }
        }
    }

    private fun releaseEffect() {
        try {
            dynamic?.release()
        } catch (_: Throwable) {
        }
        try {
            legacy?.release()
        } catch (_: Throwable) {
        }
        dynamic = null
        legacy = null
    }

    fun release() {
        releaseEffect()
        currentSession = 0
    }

    companion object {
        private val FREQUENCIES = doubleArrayOf(
            31.0, 62.0, 125.0, 250.0, 500.0, 1000.0, 2000.0, 4000.0, 8000.0, 16000.0
        )
        // DynamicsProcessing EqBand 使用频段上界截止频率。
        private val CUTOFFS = floatArrayOf(
            31f, 62f, 125f, 250f, 500f, 1000f, 2000f, 4000f, 8000f, 16000f
        )
    }
}