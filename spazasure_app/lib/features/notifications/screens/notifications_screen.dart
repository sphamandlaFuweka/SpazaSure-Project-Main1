import 'package:flutter/material.dart';
import 'package:spazasure_app/core/widgets/motion.dart';
import 'package:intl/intl.dart';
import 'package:spazasure_app/core/constants/app_colors.dart';
import 'package:spazasure_app/core/constants/app_text_styles.dart';
import 'package:spazasure_app/core/widgets/notification_detail_sheet.dart';
import 'package:spazasure_app/core/widgets/notification_popup_host.dart';
import 'package:spazasure_app/models/models.dart';
import 'package:spazasure_app/services/notification_service.dart';
import 'package:spazasure_app/core/widgets/brand_app_bar.dart';

class NotificationsScreen extends StatefulWidget {
  const NotificationsScreen({super.key});

  @override
  State<NotificationsScreen> createState() => _NotificationsScreenState();
}

class _NotificationsScreenState extends State<NotificationsScreen> {
  List<AppNotification> _notifications = [];
  bool _loading = true;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() => _loading = true);
    final notifications = await NotificationService.getNotifications();
    if (!mounted) return;
    NotificationPopupHost.unreadCount.value = notifications
        .where((n) => !n.isRead)
        .length;
    setState(() {
      _notifications = notifications;
      _loading = false;
    });
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      backgroundColor: AppColors.background,
      appBar: BrandAppBar(
        title: const Text('Notifications'),
        actions: [
          TextButton(
            onPressed: () async {
              await NotificationService.markAllAsRead();
              _load();
            },
            child: Text(
              'Mark all read',
              style: AppTextStyles.bodySmall.copyWith(
                color: Colors.white,
                fontWeight: FontWeight.w800,
              ),
            ),
          ),
        ],
      ),
      body: _loading
          ? const Center(child: CircularProgressIndicator())
          : _notifications.isEmpty
          ? Center(
              child: Column(
                mainAxisAlignment: MainAxisAlignment.center,
                children: [
                  Icon(
                    Icons.notifications_none,
                    size: 64,
                    color: AppColors.textHint,
                  ),
                  const SizedBox(height: 16),
                  Text('No notifications', style: AppTextStyles.subtitle),
                  const SizedBox(height: 8),
                  Text(
                    'You\'re all caught up!',
                    style: AppTextStyles.bodySmall,
                  ),
                ],
              ),
            )
          : RefreshIndicator(
              onRefresh: _load,
              child: ListView.builder(
                padding: const EdgeInsets.all(16),
                itemCount: _notifications.length,
                itemBuilder: (context, index) {
                  final notif = _notifications[index];
                  const icons = notificationIcons;
                  const colors = notificationColors;

                  return Entrance(
                    index: index,
                    child: Dismissible(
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
                        child: const Icon(
                          Icons.delete_outline_rounded,
                          color: Colors.white,
                        ),
                      ),
                      onDismissed: (_) => _delete(notif),
                      child: GestureDetector(
                        onTap: () => _open(notif),
                        onLongPress: () => _details(notif),
                        child: Container(
                          margin: const EdgeInsets.only(bottom: 10),
                          padding: const EdgeInsets.all(14),
                          decoration: BoxDecoration(
                            color: notif.isRead
                                ? AppColors.surface
                                : AppColors.primary.withValues(alpha: 0.04),
                            borderRadius: BorderRadius.circular(12),
                            border: notif.isRead
                                ? null
                                : Border.all(
                                    color: AppColors.primary.withValues(
                                      alpha: 0.1,
                                    ),
                                  ),
                          ),
                          child: Row(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Container(
                                width: 42,
                                height: 42,
                                decoration: BoxDecoration(
                                  color:
                                      (colors[notif.type] ??
                                              AppColors.textSecondary)
                                          .withValues(alpha: 0.1),
                                  borderRadius: BorderRadius.circular(12),
                                ),
                                child: Icon(
                                  icons[notif.type] ?? Icons.notifications,
                                  color:
                                      colors[notif.type] ??
                                      AppColors.textSecondary,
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
                                      ),
                                    ),
                                    const SizedBox(height: 2),
                                    Text(
                                      notif.body,
                                      style: AppTextStyles.bodySmall,
                                      maxLines: 2,
                                      overflow: TextOverflow.ellipsis,
                                    ),
                                    const SizedBox(height: 4),
                                    Text(
                                      _timeAgo(notif.createdAt),
                                      style: AppTextStyles.caption,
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
                },
              ),
            ),
    );
  }

  void _setRead(AppNotification notif, bool isRead) {
    setState(() {
      _notifications = [
        for (final n in _notifications)
          n.id == notif.id
              ? AppNotification(
                  id: n.id,
                  title: n.title,
                  body: n.body,
                  type: n.type,
                  createdAt: n.createdAt,
                  isRead: isRead,
                  referenceId: n.referenceId,
                )
              : n,
      ];
    });
    NotificationPopupHost.unreadCount.value = _notifications
        .where((n) => !n.isRead)
        .length;
  }

  /// One tap opens what the notification is about (the order, the deal, the chat...).
  /// A notification with nothing to open is shown in full instead.
  void _open(AppNotification notif) {
    if (!notif.isRead) {
      NotificationService.markAsRead(notif.id);
      _setRead(notif, true);
    }
    if (NotificationService.canOpen(notif.type)) {
      NotificationService.openTarget(
        Navigator.of(context),
        notif.type,
        notif.referenceId,
      );
    } else {
      _details(notif);
    }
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

  Future<void> _delete(AppNotification notif) async {
    final index = _notifications.indexWhere((n) => n.id == notif.id);
    if (index < 0) return;
    setState(() => _notifications = [..._notifications]..removeAt(index));
    NotificationPopupHost.unreadCount.value = _notifications
        .where((n) => !n.isRead)
        .length;
    final ok = await NotificationService.delete(notif.id);
    if (!mounted) return;
    if (!ok) {
      // Put it back where it was
      setState(
        () => _notifications = [..._notifications]..insert(index, notif),
      );
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('Couldn\'t delete it. Try again.')),
      );
    } else {
      ScaffoldMessenger.of(
        context,
      ).showSnackBar(const SnackBar(content: Text('Notification deleted')));
    }
  }

  String _timeAgo(DateTime date) {
    date = date.toLocal();
    final diff = DateTime.now().difference(date);
    if (diff.inMinutes < 60) return '${diff.inMinutes}m ago';
    if (diff.inHours < 24) return '${diff.inHours}h ago';
    if (diff.inDays < 7) return '${diff.inDays}d ago';
    return DateFormat('dd MMM').format(date);
  }
}
