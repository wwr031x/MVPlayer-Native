import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:qr_flutter/qr_flutter.dart';

import '../core/accounts.dart';
import '../core/app_state.dart';
import '../core/auth.dart';
import '../core/models.dart';
import '../theme.dart';
import '../widgets/common.dart';
import 'net_doctor_page.dart';

/// 平台账号登录页：支持扫码（网易云 / QQ 音乐 / 酷狗 / 汽水）与粘贴 Cookie（四平台通用）。
/// 登录成功后 Cookie 只落到本机应用私有存储，并立即用于搜索与取流。
class AccountLoginPage extends StatefulWidget {
  final MusicSource source;
  const AccountLoginPage({super.key, required this.source});

  @override
  State<AccountLoginPage> createState() => _AccountLoginPageState();
}

class _AccountLoginPageState extends State<AccountLoginPage>
    with SingleTickerProviderStateMixin {
  late TabController _tab;
  final TextEditingController _cookieCtrl = TextEditingController();

  QrLoginChallenge? _challenge;
  QrPhase _phase = QrPhase.waiting;
  String _message = '';
  bool _qrLoading = false;
  bool _cookieLoading = false;
  String? _cookieError;
  bool _polling = false;
  Timer? _pollTimer;

  PlatformAuth get _auth => AuthProviderRegistry.of(widget.source);

  @override
  void initState() {
    super.initState();
    _tab = TabController(length: _auth.supportsQr ? 2 : 1, vsync: this);
    if (_auth.supportsQr) {
      unawaited(_startQr());
    } else {
      _tab.index = 0;
    }
  }

  @override
  void dispose() {
    _pollTimer?.cancel();
    _tab.dispose();
    _cookieCtrl.dispose();
    super.dispose();
  }

  Duration get _pollInterval {
    switch (widget.source) {
      case MusicSource.kugou:
        return const Duration(milliseconds: 1700);
      case MusicSource.qishui:
        return const Duration(milliseconds: 3200);
      default:
        return const Duration(milliseconds: 2100);
    }
  }

  void _stopPolling() {
    _pollTimer?.cancel();
    _pollTimer = null;
    _polling = false;
  }

  Future<void> _startQr() async {
    _stopPolling();
    setState(() {
      _qrLoading = true;
      _phase = QrPhase.waiting;
      _message = '正在生成二维码…';
      _challenge = null;
    });
    try {
      final challenge = await _auth.createQrChallenge();
      if (!mounted) return;
      setState(() {
        _challenge = challenge;
        _qrLoading = false;
        _phase = QrPhase.waiting;
        _message = '请用手机扫码';
      });
      _pollTimer = Timer.periodic(_pollInterval, (_) => _pollOnce());
    } on AuthException catch (e) {
      if (!mounted) return;
      setState(() {
        _qrLoading = false;
        _phase = QrPhase.failed;
        _message = e.message;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _qrLoading = false;
        _phase = QrPhase.failed;
        _message = '生成二维码失败：$e';
      });
    }
  }

  Future<void> _pollOnce() async {
    final challenge = _challenge;
    if (challenge == null || _polling) return;
    _polling = true;
    try {
      final result = await _auth.pollQrChallenge(challenge);
      if (!mounted) return;
      switch (result.phase) {
        case QrPhase.waiting:
          if (result.message.isNotEmpty && result.message != _message) {
            setState(() => _message = result.message);
          }
          break;
        case QrPhase.scanned:
          if (_phase != QrPhase.scanned) {
            setState(() {
              _phase = QrPhase.scanned;
              _message = result.message.isEmpty ? '已扫码，请在手机上确认' : result.message;
            });
          }
          break;
        case QrPhase.confirmed:
          _stopPolling();
          final account = result.account;
          if (account != null) {
            await AppScope.read(context).saveAccount(account);
            if (!mounted) return;
            ScaffoldMessenger.of(context).showSnackBar(
              SnackBar(content: Text('${widget.source.label}登录成功：${account.displayName}')),
            );
            Navigator.of(context).pop(true);
          } else {
            setState(() {
              _phase = QrPhase.failed;
              _message = '登录已确认但未获取到账号信息，请刷新重试';
            });
          }
          break;
        case QrPhase.expired:
          _stopPolling();
          if (mounted) {
            setState(() {
              _phase = QrPhase.expired;
              _message = result.message.isEmpty ? '二维码已过期' : result.message;
            });
          }
          break;
        case QrPhase.failed:
          _stopPolling();
          if (mounted) {
            setState(() {
              _phase = QrPhase.failed;
              _message = result.message.isEmpty ? '登录失败' : result.message;
            });
          }
          break;
      }
    } finally {
      _polling = false;
    }
  }

  Future<void> _loginWithCookie() async {
    if (_cookieLoading) return;
    final raw = _cookieCtrl.text.trim();
    if (raw.isEmpty) {
      setState(() => _cookieError = '请先粘贴完整 Cookie');
      return;
    }
    setState(() {
      _cookieLoading = true;
      _cookieError = null;
    });
    try {
      final account = await AppScope.read(context).loginByCookie(widget.source, raw);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('${widget.source.label}登录成功：${account.displayName}')),
      );
      Navigator.of(context).pop(true);
    } on AuthException catch (e) {
      if (mounted) setState(() => _cookieError = e.message);
    } catch (e) {
      if (mounted) setState(() => _cookieError = '登录失败：$e');
    } finally {
      if (mounted) setState(() => _cookieLoading = false);
    }
  }

  Future<void> _logout() async {
    final app = AppScope.read(context);
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('退出登录？'),
        content: Text('将清除本机保存的${widget.source.label} Cookie。之后仍可重新扫码或粘贴 Cookie 登录。'),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('取消', style: TextStyle(color: AppColors.muted)),
          ),
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(true),
            child: const Text('确认退出', style: TextStyle(color: AppColors.pink, fontWeight: FontWeight.w700)),
          ),
        ],
      ),
    );
    if (ok == true) {
      await app.logoutAccount(widget.source);
      if (mounted) Navigator.of(context).pop(true);
    }
  }

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final account = app.accountOf(widget.source);
    final color = widget.source.color;

    return Scaffold(
      backgroundColor: AppColors.bg,
      appBar: AppBar(
        backgroundColor: Colors.transparent,
        elevation: 0,
        title: Text('${widget.source.label} · 账号登录'),
        actions: [
          if (account != null)
            TextButton.icon(
              onPressed: _logout,
              icon: const Icon(Icons.logout_rounded, size: 17, color: AppColors.pink),
              label: const Text('退出', style: TextStyle(color: AppColors.pink)),
            ),
        ],
        bottom: PreferredSize(
          preferredSize: const Size.fromHeight(44),
          child: TabBar(
            controller: _tab,
            labelColor: color,
            unselectedLabelColor: AppColors.muted,
            indicatorColor: color,
            tabs: [
              if (_auth.supportsQr) const Tab(text: '扫码登录'),
              const Tab(text: '粘贴 Cookie'),
            ],
          ),
        ),
      ),
      body: SafeArea(
        child: TabBarView(
          controller: _tab,
          children: [
            if (_auth.supportsQr) _buildQrTab(account, color),
            _buildCookieTab(account, color),
          ],
        ),
      ),
    );
  }

  Widget _buildQrTab(PlatformAccount? account, Color color) {
    return SingleChildScrollView(
      padding: const EdgeInsets.fromLTRB(18, 18, 18, 28),
      child: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 520),
          child: Column(
            children: [
              if (account != null) ...[
                GlassCard(
                  solid: true,
                  padding: const EdgeInsets.all(14),
                  child: Row(
                    children: [
                      Icon(Icons.verified_rounded, color: color, size: 22),
                      const SizedBox(width: 10),
                      Expanded(
                        child: Text(
                          '当前已登录：${account.displayName}${account.uid.isEmpty ? '' : '（${account.uid}）'}',
                          style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w700),
                        ),
                      ),
                    ],
                  ),
                ),
                const SizedBox(height: 14),
              ],
              GlassCard(
                solid: true,
                padding: const EdgeInsets.all(18),
                child: Column(
                  children: [
                    Container(
                      width: 252,
                      height: 252,
                      padding: const EdgeInsets.all(12),
                      decoration: BoxDecoration(
                        color: Colors.white,
                        borderRadius: BorderRadius.circular(18),
                      ),
                      child: _buildQrContent(),
                    ),
                    const SizedBox(height: 15),
                    Row(
                      mainAxisAlignment: MainAxisAlignment.center,
                      children: [
                        if (_phase == QrPhase.waiting || _phase == QrPhase.scanned)
                          const SizedBox(
                            width: 14,
                            height: 14,
                            child: CircularProgressIndicator(strokeWidth: 2),
                          ),
                        if (_phase == QrPhase.waiting || _phase == QrPhase.scanned)
                          const SizedBox(width: 8),
                        Flexible(
                          child: Text(
                            _message,
                            textAlign: TextAlign.center,
                            style: TextStyle(
                              fontSize: 13,
                              fontWeight: FontWeight.w700,
                              color: _phase == QrPhase.failed
                                  ? AppColors.pink
                                  : (_phase == QrPhase.scanned ? color : AppColors.text),
                            ),
                          ),
                        ),
                      ],
                    ),
                    const SizedBox(height: 6),
                    Text(
                      _challenge?.hint ?? '请使用对应手机 App 扫码',
                      textAlign: TextAlign.center,
                      style: const TextStyle(fontSize: 11.5, color: AppColors.muted, height: 1.45),
                    ),
                    if (_phase == QrPhase.expired ||
                        _phase == QrPhase.failed ||
                        _challenge == null)
                      Padding(
                        padding: const EdgeInsets.only(top: 12),
                        child: FilledButton.icon(
                          onPressed: _qrLoading ? null : _startQr,
                          icon: const Icon(Icons.refresh_rounded, size: 18),
                          label: Text(_qrLoading ? '生成中…' : '刷新二维码'),
                        ),
                      ),
                    const SizedBox(height: 12),
                    TextButton(
                      onPressed: () => _tab.animateTo(_auth.supportsQr ? 1 : 0),
                      child: const Text('扫码不方便？改用粘贴 Cookie'),
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 12),
              _buildDoctorEntry(color),
              const SizedBox(height: 10),
              const Text(
                '登录态仅保存在本机应用私有存储中，用于解锁该平台取流；不会写入安装包、不会上传到任何服务器。',
                textAlign: TextAlign.center,
                style: TextStyle(fontSize: 11.5, color: AppColors.muted, height: 1.5),
              ),
            ],
          ),
        ),
      ),
    );
  }

  /// 登录页底部的「网络与接口自检」入口：登录 / 封面异常时先跑一次，
  /// 逐项给出「取二维码 / 轮询 / 搜索 / 取封面」的真实结果与耗时，可一键复制。
  Widget _buildDoctorEntry(Color color) {
    return GlassCard(
      solid: true,
      padding: const EdgeInsets.all(14),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Icon(Icons.health_and_safety_rounded, size: 18, color: color),
              const SizedBox(width: 8),
              const Expanded(
                child: Text(
                  '网络与接口自检',
                  style: TextStyle(fontSize: 13.5, fontWeight: FontWeight.w800),
                ),
              ),
              GhostButton(
                label: '开始自检',
                icon: Icons.play_arrow_rounded,
                fontSize: 12,
                onTap: () => Navigator.of(context).push(
                  MaterialPageRoute<void>(builder: (_) => const NetDoctorPage()),
                ),
              ),
            ],
          ),
          const SizedBox(height: 8),
          const Text(
            '四个平台都登录不了、或封面不显示时先跑一次：逐项检测 取二维码 / 轮询 / 搜索 / 取封面，'
            '带真实耗时，异常项可一键复制成报告。',
            style: TextStyle(fontSize: 11.5, color: AppColors.muted, height: 1.5),
          ),
        ],
      ),
    );
  }

  Widget _buildQrContent() {
    if (_qrLoading || _challenge == null) {
      return const Center(child: CircularProgressIndicator(strokeWidth: 2.5));
    }
    final challenge = _challenge!;
    final png = challenge.qrPng;
    if (png != null && png.isNotEmpty) {
      // QQ 互联的二维码 key 只存在于服务端 PNG 里，直接展示原图。
      return Image.memory(
        png,
        fit: BoxFit.contain,
        gaplessPlayback: true,
        filterQuality: FilterQuality.none,
      );
    }
    if (challenge.qrData.trim().isEmpty) {
      return const Center(
        child: Text('二维码内容为空，请刷新重试', style: TextStyle(fontSize: 12, color: AppColors.muted)),
      );
    }
    return QrImageView(
      data: challenge.qrData,
      version: QrVersions.auto,
      backgroundColor: Colors.white,
      eyeStyle: const QrEyeStyle(eyeShape: QrEyeShape.square, color: Colors.black),
      dataModuleStyle: const QrDataModuleStyle(
        dataModuleShape: QrDataModuleShape.square,
        color: Colors.black,
      ),
    );
  }

  Widget _buildCookieTab(PlatformAccount? account, Color color) {
    return SingleChildScrollView(
      padding: const EdgeInsets.fromLTRB(18, 18, 18, 28),
      child: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 620),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              if (account != null) ...[
                GlassCard(
                  solid: true,
                  padding: const EdgeInsets.all(14),
                  child: Row(
                    children: [
                      Icon(Icons.verified_rounded, color: color, size: 22),
                      const SizedBox(width: 10),
                      Expanded(
                        child: Text(
                          '当前已登录：${account.displayName}${account.uid.isEmpty ? '' : '（${account.uid}）'}',
                          style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w700),
                        ),
                      ),
                    ],
                  ),
                ),
                const SizedBox(height: 14),
              ],
              GlassCard(
                solid: true,
                padding: const EdgeInsets.all(15),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Row(
                      children: [
                        Icon(Icons.cookie_rounded, size: 19, color: color),
                        const SizedBox(width: 8),
                        const Text('如何获取 Cookie',
                            style: TextStyle(fontSize: 14, fontWeight: FontWeight.w800)),
                      ],
                    ),
                    const SizedBox(height: 8),
                    Text(
                      _auth.cookieHelp,
                      style: const TextStyle(fontSize: 12.2, color: AppColors.muted, height: 1.55),
                    ),
                    const SizedBox(height: 8),
                    Row(
                      children: [
                        const Icon(Icons.link_rounded, size: 15, color: AppColors.muted),
                        const SizedBox(width: 5),
                        Expanded(
                          child: SelectableText(
                            '登录网页：${_auth.cookieUrl}',
                            style: const TextStyle(fontSize: 11.5, color: AppColors.cyan),
                          ),
                        ),
                        TextButton.icon(
                          onPressed: () {
                            Clipboard.setData(ClipboardData(text: _auth.cookieUrl));
                            AppScope.read(context).showToast('已复制登录网址，请在浏览器打开');
                          },
                          icon: const Icon(Icons.copy_rounded, size: 14),
                          label: const Text('复制网址', style: TextStyle(fontSize: 11.5)),
                        ),
                      ],
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 14),
              GlassCard(
                solid: true,
                padding: const EdgeInsets.all(15),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    const Text('粘贴完整 Cookie',
                        style: TextStyle(fontSize: 14, fontWeight: FontWeight.w800)),
                    const SizedBox(height: 4),
                    const Text(
                      '直接从浏览器 Request Headers 复制整行 Cookie 即可，前缀「Cookie:」和换行会自动清理。',
                      style: TextStyle(fontSize: 11.5, color: AppColors.muted, height: 1.45),
                    ),
                    const SizedBox(height: 10),
                    TextField(
                      controller: _cookieCtrl,
                      minLines: 5,
                      maxLines: 9,
                      autocorrect: false,
                      enableSuggestions: false,
                      style: const TextStyle(fontSize: 12, fontFamily: 'monospace', height: 1.45),
                      decoration: InputDecoration(
                        hintText: 'MUSIC_U=...; __csrf=... 或 sid_guard=...; sessionid_ss=...',
                        hintStyle: TextStyle(fontSize: 12, color: fade(AppColors.muted, 0.6)),
                        filled: true,
                        fillColor: fade(Colors.black, 0.22),
                        contentPadding: const EdgeInsets.all(12),
                        border: OutlineInputBorder(
                          borderRadius: BorderRadius.circular(12),
                          borderSide: const BorderSide(color: AppColors.line),
                        ),
                        enabledBorder: OutlineInputBorder(
                          borderRadius: BorderRadius.circular(12),
                          borderSide: const BorderSide(color: AppColors.line),
                        ),
                      ),
                    ),
                    if (_cookieError != null) ...[
                      const SizedBox(height: 9),
                      Row(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          const Padding(
                            padding: EdgeInsets.only(top: 1),
                            child: Icon(Icons.error_outline_rounded, size: 15, color: AppColors.pink),
                          ),
                          const SizedBox(width: 6),
                          Expanded(
                            child: Text(
                              _cookieError!,
                              style: const TextStyle(fontSize: 12, color: AppColors.pink, height: 1.45),
                            ),
                          ),
                        ],
                      ),
                    ],
                    const SizedBox(height: 13),
                    SizedBox(
                      width: double.infinity,
                      child: FilledButton.icon(
                        onPressed: _cookieLoading ? null : _loginWithCookie,
                        icon: _cookieLoading
                            ? const SizedBox(
                                width: 15,
                                height: 15,
                                child: CircularProgressIndicator(strokeWidth: 2, color: Colors.white),
                              )
                            : const Icon(Icons.verified_user_rounded, size: 18),
                        label: Text(_cookieLoading ? '正在校验登录态…' : '校验并登录'),
                      ),
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 12),
              _buildDoctorEntry(color),
              const SizedBox(height: 10),
              const Text(
                '校验通过后 Cookie 仅保存在本机应用私有存储，用于解锁会员曲目取流；退出登录会立即清除本机 Cookie。',
                style: TextStyle(fontSize: 11.5, color: AppColors.muted, height: 1.5),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
