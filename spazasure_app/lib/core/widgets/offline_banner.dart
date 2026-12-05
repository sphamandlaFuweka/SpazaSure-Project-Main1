import 'dart:async';

import 'package:flutter/material.dart';
import 'package:http/http.dart' as http;
import 'package:spazasure_app/core/constants/app_colors.dart';
import 'package:spazasure_app/services/api_service.dart';

/// A slim bar across the top of every screen while the app can't reach SpazaSure. It
/// checks again every 15 seconds by itself (or at once with "Try now"), and says "Back
/// online" briefly when the connection returns.
class OfflineBanner extends StatefulWidget {
  final Widget child;

  /// Tests replace the check that the server can be reached.
  final Future<bool> Function()? ping;

  const OfflineBanner({super.key, required this.child, this.ping});

  @override
  State<OfflineBanner> createState() => _OfflineBannerState();
}

class _OfflineBannerState extends State<OfflineBanner> {
  Timer? _retry;
  Timer? _hideBackOnline;
  bool _backOnline = false;
  bool _checking = false;

  @override
  void initState() {
    super.initState();
    ApiService.offline.addListener(_changed);
  }

  @override
  void dispose() {
    ApiService.offline.removeListener(_changed);
    _retry?.cancel();
    _hideBackOnline?.cancel();
    super.dispose();
  }

  void _changed() {
    if (!mounted) return;
    if (ApiService.offline.value) {
      _hideBackOnline?.cancel();
      setState(() => _backOnline = false);
      _retry ??= Timer.periodic(const Duration(seconds: 15), (_) => _check());
    } else {
      final wasOffline = _retry != null;
      _retry?.cancel();
      _retry = null;
      if (wasOffline) {
        setState(() => _backOnline = true);
        _hideBackOnline = Timer(
          const Duration(seconds: 3),
          () => mounted ? setState(() => _backOnline = false) : null,
        );
      } else {
        setState(() {});
      }
    }
  }

  Future<bool> _reachable() async {
    try {
      final res = await http
          .get(Uri.parse('${ApiService.baseUrl}/settings/public'))
          .timeout(const Duration(seconds: 8));
      return res.statusCode < 500;
    } catch (_) {
      return false;
    }
  }

  Future<void> _check() async {
    if (_checking) return;
    setState(() => _checking = true);
    final ok = await (widget.ping ?? _reachable)();
    if (!mounted) return;
    setState(() => _checking = false);
    if (ok) ApiService.offline.value = false;
  }

  @override
  Widget build(BuildContext context) {
    final offline = ApiService.offline.value;
    final show = offline || _backOnline;
    return Column(
      children: [
        AnimatedSize(
          duration: const Duration(milliseconds: 250),
          curve: Curves.easeOut,
          child: !show
              ? const SizedBox(width: double.infinity)
              : Material(
                  color: offline ? AppColors.ink : AppColors.success,
                  child: SafeArea(
                    bottom: false,
                    child: Padding(
                      padding: const EdgeInsets.fromLTRB(16, 6, 8, 6),
                      child: Row(
                        children: [
                          Icon(
                            offline
                                ? Icons.cloud_off_rounded
                                : Icons.cloud_done_rounded,
                            color: Colors.white,
                            size: 18,
                          ),
                          const SizedBox(width: 10),
                          Expanded(
                            child: Text(
                              offline
                                  ? 'You\'re offline. We\'ll keep trying.'
                                  : 'Back online',
                              style: const TextStyle(
                                color: Colors.white,
                                fontWeight: FontWeight.w700,
                                fontSize: 13,
                              ),
                            ),
                          ),
                          if (offline)
                            TextButton(
                              onPressed: _checking ? null : _check,
                              style: TextButton.styleFrom(
                                foregroundColor: Colors.white,
                              ),
                              child: Text(_checking ? 'Checking…' : 'Try now'),
                            ),
                        ],
                      ),
                    ),
                  ),
                ),
        ),
        Expanded(
          child: MediaQuery.removePadding(
            context: context,
            removeTop: show,
            child: widget.child,
          ),
        ),
      ],
    );
  }
}
