import 'package:spazasure_app/features/notifications/screens/notification_detail_screen.dart';
import 'package:flutter/material.dart';
import 'package:intl/intl.dart';
import 'package:spazasure_app/core/constants/app_colors.dart';
import 'package:spazasure_app/core/constants/app_text_styles.dart';
import 'package:spazasure_app/core/widgets/brand_app_bar.dart';
import 'package:spazasure_app/core/widgets/motion.dart';
import 'package:spazasure_app/core/widgets/notification_detail_sheet.dart';
import 'package:spazasure_app/core/widgets/notification_popup_host.dart';
import 'package:spazasure_app/models/models.dart';
import 'package:spazasure_app/services/notification_service.dart';

/// A filter chip above the list: which notifications it keeps.
class _Filter {
  final String label;
  final bool Function(AppNotification) keeps;
  const _Filter(this.label, this.keeps);
}

final _filters = <_Filter>[
  _Filter('All', (_) => true),
  _Filter('Unread', (n) => !n.isRead),
  _Filter('Orders', (n) => n.type == 'order' || n.type == 'delivery'),
  _Filter('Deals', (n) => n.type == 'group_buy'),
  _Filter('Messages', (n) => n.type == 'chat'),
  _Filter(
    'Account',
    (n) =>
        n.type == 'account' ||
        n.type == 'compliance' ||
        n.type == 'wallet' ||
        n.type == 'report',
  ),
];

/// The notification inbox: grouped by day, filterable, loads more as you scroll.
/// Tap opens what a notification is about; swipe deletes it (with Undo); the ...
/// button or a long press shows it in full with its actions.
class NotificationsScreen extends StatefulWidget {
  const NotificationsScreen({super.key});

  @override
  State<NotificationsScreen> createState() => _NotificationsScreenState();
}

class _NotificationsScreenState extends State<NotificationsScreen> {
  static const _pageSize = 20;

  final _scroll = ScrollController();
  List<AppNotification> _notifications = [];
  int _page = 0;
  bool _loading = true;
  bool _loadingMore = false;
  bool _hasMore = true;
  String? _error;
  int _filter = 0;

  @override
  void initState() {
    super.initState();
    _scroll.addListener(_maybeLoadMore);
    _load();
  }

  @override
  void dispose() {
    _scroll.dispose();
    super.dispose();
  }

  void _updateBadge() => NotificationPopupHost.unreadCount.value =
      _notifications.where((n) => !n.isRead).length;

  Future<void> _load() async {
    setState(() {
      _loading = _notifications.isEmpty;
      _error = null;
    });
    try {
      final first = await NotificationService.getNotifications(
        page: 1,
        pageSize: _pageSize,
        throwOnError: true,
      );
      if (!mounted) return;
      setState(() {
        _notifications = first;
        _page = 1;
        _hasMore = first.length == _pageSize;
        _loading = false;
      });
      _updateBadge();
    } catch (_) {
      if (!mounted) return;
      setState(() {
        _loading = false;
        _error = 'Notifications couldn\'t load. Check your connection.';
      });
    }
  }

  void _maybeLoadMore() {
    if (!_hasMore || _loadingMore || _loading) return;
    if (_scroll.position.pixels > _scroll.position.maxScrollExtent - 300) {
      _loadMore();
    }
  }

  Future<void> _loadMore() async {
    setState(() => _loadingMore = true);
    try {
      final next = await NotificationService.getNotifications(
        page: _page + 1,
        pageSize: _pageSize,
        throwOnError: true,
      );
      if (!mounted) return;
      final known = _notifications.map((n) => n.id).toSet();
      setState(() {
        _notifications = [
          ..._notifications,
          ...next.where((n) => !known.contains(n.id)),
        ];
        _page++;
        _hasMore = next.length == _pageSize;
      });
    } catch (_) {
      // Tried again on the next scroll
    } finally {
      if (mounted) setState(() => _loadingMore = false);
    }
  }

  Future<void> _markAllRead() async {
    if (!_notifications.any((n) => !n.isRead)) return;
    setState(() {
      _notifications = [for (final n in _notifications) _withRead(n, true)];
    });
    _updateBadge();
    await NotificationService.markAllAsRead();
  }

  static AppNotification _withRead(AppNotification n, bool isRead) =>
      AppNotification(
        id: n.id,
        title: n.title,
        body: n.body,
        type: n.type,
        createdAt: n.createdAt,
        isRead: isRead,
        referenceId: n.referenceId,
      );

  void _setRead(AppNotification notif, bool isRead) {
    setState(() {
      _notifications = [
        for (final n in _notifications)
          n.id == notif.id ? _withRead(n, isRead) : n,
      ];
    });
    _updateBadge();
  }

  /// A tap goes straight to what the notification is about (the order, the wallet, the deal),
  /// where the person can act. Notifications with nothing to open show on their own page.
  /// A long press shows the whole message.
  void _open(AppNotification notif) {
    if (NotificationService.opensDirectly(notif.type)) {
      if (!notif.isRead) _setRead(notif, true);
      NotificationService.open(Navigator.of(context), notification: notif);
      return;
    }
    Navigator.of(context).push(
      MaterialPageRoute(
        builder: (_) => NotificationDetailScreen(
          notification: notif,
          onReadChanged: (n, isRead) => _setRead(n, isRead),
          onDeleted: _delete,
        ),
      ),
    );
  }

  /// The whole message, with open, mark as unread and delete.
  void _details(AppNotification notif) {
    if (!notif.isRead) {
      NotificationService.markAsRead(notif.id);
      _setRead(notif, true);
    }
    final shown = _notifications.firstWhere(
      (n) => n.id == notif.id,
      orElse: () => notif,
    );
    showNotificationDetail(
      context,
      shown,
      onToggleRead: () {
        if (shown.isRead) {
          NotificationService.markAsUnread(shown.id);
        } else {
          NotificationService.markAsRead(shown.id);
        }
        _setRead(shown, !shown.isRead);
      },
      onDelete: () => _delete(shown),
    );
  }

  /// Takes it off the list at once and deletes it for good unless Undo is pressed.
  void _delete(AppNotification notif) {
    final index = _notifications.indexWhere((n) => n.id == notif.id);
    if (index < 0) return;
    setState(() => _notifications = [..._notifications]..removeAt(index));
    _updateBadge();
    final messenger = ScaffoldMessenger.of(context)..hideCurrentSnackBar();
    messenger
        .showSnackBar(
          SnackBar(
            content: const Text('Notification deleted'),
            duration: const Duration(seconds: 4),
            action: SnackBarAction(label: 'Undo', onPressed: () {}),
          ),
        )
        .closed
        .then((reason) async {
          if (reason == SnackBarClosedReason.action) {
            if (!mounted) return;
            setState(() {
              final at = index.clamp(0, _notifications.length);
              _notifications = [..._notifications]..insert(at, notif);
            });
            _updateBadge();
            return;
          }
          final ok = await NotificationService.delete(notif.id);
          if (!ok && mounted) {
            setState(
              () =>
                  _notifications = [..._notifications, notif]
                    ..sort((a, b) => b.createdAt.compareTo(a.createdAt)),
            );
            _updateBadge();
            messenger.showSnackBar(
              const SnackBar(content: Text('Couldn\'t delete it. Try again.')),
            );
          }
        });
  }

  /// "Today", "Yesterday", or the date.
  static String _dayLabel(DateTime date) {
    final local = date.toLocal();
    final now = DateTime.now();
    final day = DateTime(local.year, local.month, local.day);
    final today = DateTime(now.year, now.month, now.day);
    final diff = today.difference(day).inDays;
    if (diff == 0) return 'Today';
    if (diff == 1) return 'Yesterday';
    if (diff < 7) return DateFormat('EEEE').format(local);
    return DateFormat('d MMMM yyyy').format(local);
  }

  String _timeAgo(DateTime date) {
    date = date.toLocal();
    final diff = DateTime.now().difference(date);
    if (diff.inMinutes < 1) return 'Just now';
    if (diff.inMinutes < 60) return '${diff.inMinutes}m ago';
    if (diff.inHours < 24) return '${diff.inHours}h ago';
    return DateFormat('HH:mm').format(date);
  }

  @override
  Widget build(BuildContext context) {
    final shown = _notifications.where(_filters[_filter].keeps).toList();
    final unread = _notifications.where((n) => !n.isRead).length;

    // Day headings between the cards
    final rows = <Object>[];
    String? lastDay;
    for (final n in shown) {
      final day = _dayLabel(n.createdAt);
      if (day != lastDay) {
        rows.add(day);
        lastDay = day;
      }
      rows.add(n);
    }

    return Scaffold(
      backgroundColor: AppColors.background,
      appBar: BrandAppBar(
        title: Text(unread > 0 ? 'Notifications ($unread)' : 'Notifications'),
        actions: [
          IconButton(
            tooltip: 'Mark all as read',
            onPressed: unread == 0 ? null : _markAllRead,
            icon: const Icon(Icons.done_all_rounded),
          ),
        ],
      ),
      body: Column(
        children: [
          SizedBox(
            height: 52,
            child: ListView.separated(
              scrollDirection: Axis.horizontal,
              padding: const EdgeInsets.fromLTRB(16, 10, 16, 4),
              itemCount: _filters.length,
              separatorBuilder: (_, __) => const SizedBox(width: 8),
              itemBuilder: (_, i) => ChoiceChip(
                label: Text(
                  i == 1 && unread > 0 ? 'Unread ($unread)' : _filters[i].label,
                ),
                selected: _filter == i,
                onSelected: (_) => setState(() => _filter = i),
              ),
            ),
          ),
          Expanded(
            child: _loading
                ? const Center(child: CircularProgressIndicator())
                : _error != null && _notifications.isEmpty
                ? _Message(
                    icon: Icons.wifi_off_rounded,
                    title: 'Couldn\'t load notifications',
                    body: _error!,
                    action: FilledButton(
                      onPressed: _load,
                      child: const Text('Try again'),
                    ),
                  )
                : RefreshIndicator(
                    onRefresh: _load,
                    child: shown.isEmpty
                        ? ListView(
                            physics: const AlwaysScrollableScrollPhysics(),
                            children: [
                              const SizedBox(height: 80),
                              _Message(
                                icon: Icons.notifications_none,
                                title: _filter == 0
                                    ? 'No notifications'
                                    : 'Nothing here',
                                body: _filter == 0
                                    ? 'You\'re all caught up!'
                                    : 'No ${_filters[_filter].label.toLowerCase()} notifications right now.',
                                action: _filter == 0
                                    ? null
                                    : TextButton(
                                        onPressed: () =>
                                            setState(() => _filter = 0),
                                        child: const Text('Show all'),
                                      ),
                              ),
                            ],
                          )
                        : ListView.builder(
                            controller: _scroll,
                            physics: const AlwaysScrollableScrollPhysics(),
                            padding: const EdgeInsets.fromLTRB(16, 4, 16, 24),
                            itemCount: rows.length + (_hasMore ? 1 : 0),
                            itemBuilder: (context, index) {
                              if (index >= rows.length) {
                                return const Padding(
                                  padding: EdgeInsets.all(16),
                                  child: Center(
                                    child: SizedBox(
                                      width: 22,
                                      height: 22,
                                      child: CircularProgressIndicator(
                                        strokeWidth: 2,
                                      ),
                                    ),
                                  ),
                                );
                              }
                              final row = rows[index];
                              if (row is String) {
                                return Padding(
                                  padding: const EdgeInsets.fromLTRB(
                                    4,
                                    12,
                                    4,
                                    8,
                                  ),
                                  child: Text(
                                    row,
                                    style: AppTextStyles.caption.copyWith(
                                      fontWeight: FontWeight.w800,
                                      color: AppColors.ink2,
                                      letterSpacing: 0.3,
                                    ),
                                  ),
                                );
                              }
                              final notif = row as AppNotification;
                              return Entrance(
                                index: index,
                                child: _card(notif),
                              );
                            },
                          ),
                  ),
          ),
        ],
      ),
    );
  }

  Widget _card(AppNotification notif) {
    final color = notificationColors[notif.type] ?? AppColors.textSecondary;
    return Dismissible(
      key: ValueKey(notif.id),
      direction: DismissDirection.endToStart,
      background: Container(
        margin: const EdgeInsets.only(bottom: 10),
        padding: const EdgeInsets.symmetric(horizontal: 20),
        alignment: Alignment.centerRight,
        decoration: BoxDecoration(
          color: AppColors.error,
          borderRadius: BorderRadius.circular(12),
        ),
        child: const Icon(Icons.delete_outline_rounded, color: Colors.white),
      ),
      onDismissed: (_) => _delete(notif),
      child: Semantics(
        button: true,
        label: notif.title,
        child: GestureDetector(
          onTap: () => _open(notif),
          onLongPress: () => _details(notif),
          child: Container(
            margin: const EdgeInsets.only(bottom: 10),
            padding: const EdgeInsets.fromLTRB(14, 14, 4, 14),
            decoration: BoxDecoration(
              color: notif.isRead
                  ? AppColors.surface
                  : AppColors.primary.withValues(alpha: 0.04),
              borderRadius: BorderRadius.circular(12),
              border: notif.isRead
                  ? null
                  : Border.all(color: AppColors.primary.withValues(alpha: 0.1)),
            ),
            child: Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Container(
                  width: 42,
                  height: 42,
                  decoration: BoxDecoration(
                    color: color.withValues(alpha: 0.1),
                    borderRadius: BorderRadius.circular(12),
                  ),
                  child: Icon(
                    notificationIcons[notif.type] ?? Icons.notifications,
                    color: color,
                    size: 22,
                  ),
                ),
                const SizedBox(width: 12),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        notif.title,
                        style: AppTextStyles.subtitle.copyWith(
                          fontSize: 14,
                          fontWeight: notif.isRead
                              ? FontWeight.w600
                              : FontWeight.w800,
                        ),
                      ),
                      const SizedBox(height: 2),
                      Text(
                        notif.body,
                        style: AppTextStyles.bodySmall,
                        maxLines: 2,
                        overflow: TextOverflow.ellipsis,
                      ),
                      const SizedBox(height: 6),
                      Row(
                        children: [
                          Text(
                            _timeAgo(notif.createdAt),
                            style: AppTextStyles.caption,
                          ),
                          if (NotificationService.canOpen(notif.type)) ...[
                            const Spacer(),
                            Text(
                              '${NotificationService.actionLabel(notif.type)} ›',
                              style: AppTextStyles.caption.copyWith(
                                color: AppColors.primary,
                                fontWeight: FontWeight.w800,
                              ),
                            ),
                          ],
                        ],
                      ),
                    ],
                  ),
                ),
                Column(
                  children: [
                    if (!notif.isRead)
                      Container(
                        width: 8,
                        height: 8,
                        margin: const EdgeInsets.only(top: 4),
                        decoration: const BoxDecoration(
                          color: AppColors.primary,
                          shape: BoxShape.circle,
                        ),
                      ),
                    IconButton(
                      tooltip: 'More',
                      visualDensity: VisualDensity.compact,
                      icon: const Icon(
                        Icons.more_horiz_rounded,
                        color: AppColors.ink3,
                      ),
                      onPressed: () => _details(notif),
                    ),
                  ],
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

/// An empty or error state: an icon, a title, a line of text and an optional button.
class _Message extends StatelessWidget {
  final IconData icon;
  final String title;
  final String body;
  final Widget? action;

  const _Message({
    required this.icon,
    required this.title,
    required this.body,
    this.action,
  });

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.all(24),
    child: Column(
      mainAxisSize: MainAxisSize.min,
      children: [
        Icon(icon, size: 64, color: AppColors.textHint),
        const SizedBox(height: 16),
        Text(title, style: AppTextStyles.subtitle, textAlign: TextAlign.center),
        const SizedBox(height: 8),
        Text(body, style: AppTextStyles.bodySmall, textAlign: TextAlign.center),
        if (action != null) ...[const SizedBox(height: 16), action!],
      ],
    ),
  );
}
