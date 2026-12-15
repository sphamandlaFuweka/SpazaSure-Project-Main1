import 'dart:async';
import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:http/http.dart' as http;
import 'package:in_app_update/in_app_update.dart';
import 'package:package_info_plus/package_info_plus.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:spazasure_app/core/app_store_channel.dart';
import 'package:spazasure_app/core/i18n/app_language.dart';
import 'package:spazasure_app/services/api_service.dart';
import 'package:url_launcher/url_launcher.dart';

/// What the server says about app versions (set by admins under Settings > App updates).
@visibleForTesting
class AppUpdateInfo {
  final int latestBuild;
  final int minimumBuild;
  final String? message;
  final String androidUrl;
  final String iosUrl;

  const AppUpdateInfo({
    required this.latestBuild,
    required this.minimumBuild,
    this.message,
    this.androidUrl = androidStoreUrl,
    this.iosUrl = 'https://apps.apple.com/za/app/spazasure/id6842252795',
  });

  factory AppUpdateInfo.fromJson(Map<String, dynamic> json) => AppUpdateInfo(
    latestBuild: (json['latestBuild'] as num?)?.toInt() ?? 0,
    minimumBuild: (json['minimumBuild'] as num?)?.toInt() ?? 0,
    message: (json['message'] as String?)?.trim().isEmpty ?? true
        ? null
        : (json['message'] as String).trim(),
    // The server's link is the Play Store page; a Huawei build always uses AppGallery
    androidUrl: isHuaweiBuild
        ? appGalleryUrl
        : json['androidUrl'] as String? ?? playStoreUrl,
    iosUrl:
        json['iosUrl'] as String? ??
        'https://apps.apple.com/za/app/spazasure/id6842252795',
  );

  /// "required" when this build is older than the minimum, "available" when older than the
  /// latest, else null.
  String? decisionFor(int build) {
    if (build <= 0) return null;
    if (minimumBuild > 0 && build < minimumBuild) return 'required';
    if (latestBuild > 0 && build < latestBuild) return 'available';
    return null;
  }
}

/// Asks people on an older app to update, on Android and iPhone. Checks when the app opens
/// and again when someone comes back to it. Admins control it with the latest and minimum
/// build numbers; "Later" is remembered for a day. When admins haven't set a latest build,
/// Android falls back to Google Play's own update check.
class PlayStoreUpdatePrompt extends StatefulWidget {
  const PlayStoreUpdatePrompt({
    required this.navigatorKey,
    required this.child,
    this.fetchInfo,
    this.currentBuild,
    super.key,
  });

  final GlobalKey<NavigatorState> navigatorKey;
  final Widget child;

  /// Tests replace the server call and the app's own build number.
  @visibleForTesting
  final Future<AppUpdateInfo?> Function()? fetchInfo;
  @visibleForTesting
  final Future<int> Function()? currentBuild;

  @override
  State<PlayStoreUpdatePrompt> createState() => _PlayStoreUpdatePromptState();
}

class _PlayStoreUpdatePromptState extends State<PlayStoreUpdatePrompt>
    with WidgetsBindingObserver {
  static const _snoozeKey = 'app_update_snoozed';
  static const _checkEvery = Duration(hours: 6);

  StreamSubscription<InstallStatus>? _updateSubscription;
  bool _completingFlexibleUpdate = false;
  bool _showing = false;
  bool _required = false;
  DateTime? _lastCheck;

  bool get _isAndroid =>
      !kIsWeb && defaultTargetPlatform == TargetPlatform.android;
  bool get _isIos => !kIsWeb && defaultTargetPlatform == TargetPlatform.iOS;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    WidgetsBinding.instance.addPostFrameCallback((_) {
      unawaited(_checkSoon());
    });
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    unawaited(_stopListeningForUpdate());
    super.dispose();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state != AppLifecycleState.resumed) return;
    // A required update keeps asking every time the app comes back
    final due =
        _required ||
        _lastCheck == null ||
        DateTime.now().difference(_lastCheck!) > _checkEvery;
    if (due) unawaited(_check());
  }

  Future<void> _checkSoon() async {
    await Future<void>.delayed(const Duration(seconds: 4));
    if (mounted) await _check();
  }

  Future<void> _check() async {
    if (!(_isAndroid || _isIos) || _showing) return;
    _lastCheck = DateTime.now();

    final info = await (widget.fetchInfo ?? _fetchInfo)();
    final build = await (widget.currentBuild ?? _currentBuild)();
    final decision = info?.decisionFor(build);
    _required = decision == 'required';

    if (decision == 'required') {
      await _showRequired(info!);
    } else if (decision == 'available') {
      if (await _snoozed(info!.latestBuild)) return;
      await _showAvailable(info);
    } else if (_isAndroid &&
        !isHuaweiBuild &&
        (info == null || info.latestBuild == 0)) {
      await _checkGooglePlay();
    }
  }

  Future<int> _currentBuild() async {
    try {
      return int.tryParse((await PackageInfo.fromPlatform()).buildNumber) ?? 0;
    } catch (_) {
      return 0;
    }
  }

  Future<AppUpdateInfo?> _fetchInfo() async {
    try {
      final res = await http
          .get(Uri.parse('${ApiService.baseUrl}/settings/public'))
          .timeout(const Duration(seconds: 10));
      if (res.statusCode != 200) return null;
      final body = jsonDecode(res.body) as Map<String, dynamic>;
      final update = (body['data'] as Map?)?['appUpdate'];
      return update is Map
          ? AppUpdateInfo.fromJson(Map<String, dynamic>.from(update))
          : null;
    } catch (error) {
      debugPrint('App update check failed: $error');
      return null;
    }
  }

  Future<bool> _snoozed(int build) async {
    final prefs = await SharedPreferences.getInstance();
    final saved = prefs.getString(_snoozeKey)?.split('|');
    if (saved == null || saved.length != 2 || saved[0] != '$build') {
      return false;
    }
    final until = DateTime.tryParse(saved[1]);
    return until != null && DateTime.now().isBefore(until);
  }

  Future<void> _snooze(int build) async {
    final prefs = await SharedPreferences.getInstance();
    await prefs.setString(
      _snoozeKey,
      '$build|${DateTime.now().add(const Duration(days: 1)).toIso8601String()}',
    );
  }

  Future<void> _showAvailable(AppUpdateInfo info) async {
    final navigator = widget.navigatorKey.currentState;
    if (navigator == null || !navigator.mounted) return;
    _showing = true;
    final update = await showDialog<bool>(
      context: navigator.context,
      builder: (context) => AlertDialog(
        title: Text(tr('update.available.title')),
        content: Text(info.message ?? tr('update.available.message')),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context, false),
            child: Text(tr('update.action.later')),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, true),
            child: Text(tr('update.action.install')),
          ),
        ],
      ),
    );
    _showing = false;
    if (update == true) {
      await _update(info, immediate: false);
    } else {
      await _snooze(info.latestBuild);
    }
  }

  Future<void> _showRequired(AppUpdateInfo info) async {
    final navigator = widget.navigatorKey.currentState;
    if (navigator == null || !navigator.mounted) return;
    _showing = true;
    await showDialog<void>(
      context: navigator.context,
      barrierDismissible: false,
      builder: (context) => PopScope(
        canPop: false,
        child: AlertDialog(
          title: Text(tr('update.required.title')),
          content: Text(info.message ?? tr('update.required.message')),
          actions: [
            FilledButton(
              onPressed: () => _update(info, immediate: true),
              child: Text(tr('update.action.install')),
            ),
          ],
        ),
      ),
    );
    _showing = false;
  }

  /// Android: Google Play's in-app update when Play offers it, else the store page.
  /// iPhone: the App Store page.
  Future<void> _update(AppUpdateInfo info, {required bool immediate}) async {
    if (_isAndroid && !isHuaweiBuild) {
      try {
        final play = await InAppUpdate.checkForUpdate();
        if (play.updateAvailability == UpdateAvailability.updateAvailable) {
          if (immediate && play.immediateUpdateAllowed) {
            await _startImmediateUpdate();
            return;
          }
          if (!immediate && play.flexibleUpdateAllowed) {
            await _startFlexibleUpdate();
            return;
          }
        }
      } on PlatformException catch (error) {
        debugPrint('Play Store update check failed: $error');
      } on MissingPluginException catch (error) {
        debugPrint('Play Store update check is unavailable: $error');
      }
    }
    await _openStore(_isIos ? info.iosUrl : info.androidUrl);
  }

  Future<void> _openStore(String url) async {
    final opened = await launchUrl(
      Uri.parse(url),
      mode: LaunchMode.externalApplication,
    );
    if (!opened) _showUpdateFailure();
  }

  /// When admins haven't set a latest build: Google Play's own check (Android only).
  Future<void> _checkGooglePlay() async {
    try {
      final update = await InAppUpdate.checkForUpdate();
      if (update.updateAvailability != UpdateAvailability.updateAvailable ||
          (!update.flexibleUpdateAllowed && !update.immediateUpdateAllowed)) {
        return;
      }

      final navigator = widget.navigatorKey.currentState;
      if (navigator == null || !navigator.mounted) return;
      _showing = true;
      final shouldUpdate = await showDialog<bool>(
        context: navigator.context,
        builder: (context) => AlertDialog(
          title: Text(tr('update.available.title')),
          content: Text(tr('update.available.message')),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(context, false),
              child: Text(tr('update.action.later')),
            ),
            FilledButton(
              onPressed: () => Navigator.pop(context, true),
              child: Text(tr('update.action.install')),
            ),
          ],
        ),
      );
      _showing = false;
      if (shouldUpdate != true || !mounted) return;

      if (update.flexibleUpdateAllowed) {
        await _startFlexibleUpdate();
      } else if (update.immediateUpdateAllowed) {
        await _startImmediateUpdate();
      }
    } on PlatformException catch (error) {
      _showing = false;
      debugPrint('Play Store update check failed: $error');
    } on MissingPluginException catch (error) {
      _showing = false;
      debugPrint('Play Store update check is unavailable: $error');
    }
  }

  Future<void> _startFlexibleUpdate() async {
    _updateSubscription = InAppUpdate.installUpdateListener.listen(
      (status) {
        if (status == InstallStatus.downloaded) {
          unawaited(_completeFlexibleUpdate());
        } else if (status == InstallStatus.failed) {
          unawaited(_stopListeningForUpdate());
          _showUpdateFailure();
        }
      },
      onError: (Object error, StackTrace stackTrace) {
        debugPrint('Play Store update download failed: $error');
        unawaited(_stopListeningForUpdate());
        _showUpdateFailure();
      },
    );

    try {
      final result = await InAppUpdate.startFlexibleUpdate();
      if (result != AppUpdateResult.success) {
        await _stopListeningForUpdate();
        if (result == AppUpdateResult.inAppUpdateFailed) {
          _showUpdateFailure();
        }
      }
    } on PlatformException catch (error) {
      debugPrint('Could not start Play Store update: $error');
      await _stopListeningForUpdate();
      _showUpdateFailure();
    } on MissingPluginException catch (error) {
      debugPrint('Play Store update is unavailable: $error');
      await _stopListeningForUpdate();
      _showUpdateFailure();
    }
  }

  Future<void> _completeFlexibleUpdate() async {
    if (_completingFlexibleUpdate) return;
    _completingFlexibleUpdate = true;
    try {
      await InAppUpdate.completeFlexibleUpdate();
    } on PlatformException catch (error) {
      debugPrint('Could not install Play Store update: $error');
      _showUpdateFailure();
    } on MissingPluginException catch (error) {
      debugPrint('Play Store update is unavailable: $error');
      _showUpdateFailure();
    } finally {
      await _stopListeningForUpdate();
      _completingFlexibleUpdate = false;
    }
  }

  Future<void> _startImmediateUpdate() async {
    try {
      final result = await InAppUpdate.performImmediateUpdate();
      if (result == AppUpdateResult.inAppUpdateFailed) {
        _showUpdateFailure();
      }
    } on PlatformException catch (error) {
      debugPrint('Could not start Play Store update: $error');
      _showUpdateFailure();
    } on MissingPluginException catch (error) {
      debugPrint('Play Store update is unavailable: $error');
      _showUpdateFailure();
    }
  }

  Future<void> _stopListeningForUpdate() async {
    final subscription = _updateSubscription;
    _updateSubscription = null;
    await subscription?.cancel();
  }

  void _showUpdateFailure() {
    if (!mounted) return;
    final context = widget.navigatorKey.currentContext;
    if (context == null) return;
    ScaffoldMessenger.maybeOf(
      context,
    )?.showSnackBar(SnackBar(content: Text(tr('update.error'))));
  }

  @override
  Widget build(BuildContext context) => widget.child;
}
