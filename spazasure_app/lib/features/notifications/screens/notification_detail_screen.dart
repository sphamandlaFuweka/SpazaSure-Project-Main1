import 'package:flutter/material.dart';
import 'package:intl/intl.dart';
import 'package:spazasure_app/core/constants/app_colors.dart';
import 'package:spazasure_app/core/constants/app_text_styles.dart';
import 'package:spazasure_app/core/widgets/brand_app_bar.dart';
import 'package:spazasure_app/core/widgets/notification_detail_sheet.dart';
import 'package:spazasure_app/core/widgets/notification_popup_host.dart';
import 'package:spazasure_app/features/notifications/widgets/notification_subject.dart';
import 'package:spazasure_app/models/models.dart';
import 'package:spazasure_app/services/notification_service.dart';

/// One notification on its own page: what it says and when, and one button to what it is
/// about (the order, the deal, the chat). Opening it marks it read. Opened from the inbox,
/// a pop-up, or a phone notification (by id, loaded from the server).
class NotificationDetailScreen extends StatefulWidget {
  /// The notification, when it is already loaded (inbox, pop-up)
  final AppNotification? notification;

  /// Its id, to load it (a phone notification)
  final String? notificationId;

  /// What a phone notification said, used if it can't be loaded
  final String? fallbackType;
  final String? fallbackReferenceId;

  /// Told when it is marked unread or deleted here, so the inbox can update
  final void Function(AppNotification notification, bool isRead)? onReadChanged;
  final void Function(AppNotification notification)? onDeleted;

  const NotificationDetailScreen({
    super.key,
    this.notification,
    this.notificationId,
    this.fallbackType,
    this.fallbackReferenceId,
    this.onReadChanged,
    this.onDeleted,
  });

  @override
  State<NotificationDetailScreen> createState() =>
      _NotificationDetailScreenState();
}

class _NotificationDetailScreenState extends State<NotificationDetailScreen> {
  AppNotification? _n;
  bool _loading = false;
  bool _missing = false;

  @override
  void initState() {
    super.initState();
    _n = widget.notification;
    if (_n != null) {
      _markRead();
    } else if (widget.notificationId?.isNotEmpty == true) {
      _load();
    } else {
      _missing = true;
    }
  }

  Future<void> _load() async {
    setState(() => _loading = true);
    final n = await NotificationService.getOne(widget.notificationId!);
    if (!mounted) return;
    setState(() {
      _n = n;
      _loading = false;
      _missing = n == null;
    });
    if (n != null) _markRead();
  }

  void _markRead() {
    final n = _n!;
    if (n.isRead) return;
    NotificationService.markAsRead(n.id);
    _n = _with(n, true);
    widget.onReadChanged?.call(n, true);
    final unread = NotificationPopupHost.unreadCount.value;
    if (unread > 0) NotificationPopupHost.unreadCount.value = unread - 1;
  }

  static AppNotification _with(AppNotification n, bool isRead) =>
      AppNotification(
        id: n.id,
        title: n.title,
        body: n.body,
        type: n.type,
        createdAt: n.createdAt,
        isRead: isRead,
        referenceId: n.referenceId,
      );

  void _markUnread() {
    final n = _n!;
    NotificationService.markAsUnread(n.id);
    widget.onReadChanged?.call(n, false);
    NotificationPopupHost.unreadCount.value++;
    ScaffoldMessenger.of(
      context,
    ).showSnackBar(const SnackBar(content: Text('Marked as unread')));
    Navigator.of(context).pop();
  }

  void _delete() {
    final n = _n!;
    final onDeleted = widget.onDeleted;
    if (onDeleted != null) {
      // The inbox deletes it and offers Undo
      onDeleted(n);
    } else {
      NotificationService.delete(n.id);
      ScaffoldMessenger.of(
        context,
      ).showSnackBar(const SnackBar(content: Text('Notification deleted')));
    }
    Navigator.of(context).pop();
  }

  void _openTarget() {
    final type = _n?.type ?? widget.fallbackType;
    if (type == null) return;
    NotificationService.openTarget(
      Navigator.of(context),
      type,
      _n?.referenceId ?? widget.fallbackReferenceId,
    );
  }

  @override
  Widget build(BuildContext context) {
    final n = _n;
    final type = n?.type ?? widget.fallbackType ?? 'system';
    final color = notificationColors[type] ?? AppColors.textSecondary;
    final referenceId = n?.referenceId ?? widget.fallbackReferenceId;
    // Orders show inside the notification with their own actions
    final subjectHasActions =
        (type == 'order' || type == 'delivery') &&
        NotificationSubject.shows(type, referenceId);
    final canOpen = NotificationService.canOpen(type) && !subjectHasActions;
    return Scaffold(
      backgroundColor: AppColors.background,
      appBar: BrandAppBar(
        title: const Text('Notification'),
        actions: [
          if (n != null) ...[
            IconButton(
              tooltip: 'Mark as unread',
              onPressed: _markUnread,
              icon: const Icon(Icons.mark_email_unread_outlined),
            ),
            IconButton(
              tooltip: 'Delete',
              onPressed: _delete,
              icon: const Icon(Icons.delete_outline_rounded),
            ),
          ],
        ],
      ),
      body: _loading
          ? const Center(child: CircularProgressIndicator())
          : n == null
          ? Center(
              child: Padding(
                padding: const EdgeInsets.all(24),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    const Icon(
                      Icons.notifications_off_outlined,
                      size: 56,
                      color: AppColors.textHint,
                    ),
                    const SizedBox(height: 12),
                    Text(
                      _missing
                          ? 'This notification is no longer here.'
                          : 'Couldn\'t load this notification.',
                      textAlign: TextAlign.center,
                      style: AppTextStyles.subtitle,
                    ),
                    const SizedBox(height: 16),
                    NotificationSubject(type: type, referenceId: referenceId),
                    const SizedBox(height: 12),
                    if (canOpen)
                      FilledButton(
                        onPressed: _openTarget,
                        child: Text(NotificationService.actionLabel(type)),
                      ),
                    TextButton(
                      onPressed: () =>
                          Navigator.of(context).pushNamed('/notifications'),
                      child: const Text('Open all notifications'),
                    ),
                  ],
                ),
              ),
            )
          : ListView(
              padding: const EdgeInsets.fromLTRB(20, 24, 20, 32),
              children: [
                Row(
                  children: [
                    Container(
                      width: 52,
                      height: 52,
                      decoration: BoxDecoration(
                        color: color.withValues(alpha: 0.1),
                        borderRadius: BorderRadius.circular(16),
                      ),
                      child: Icon(
                        notificationIcons[type] ?? Icons.notifications,
                        color: color,
                        size: 26,
                      ),
                    ),
                    const SizedBox(width: 14),
                    Expanded(
                      child: Text(
                        DateFormat(
                          'EEEE d MMMM yyyy, HH:mm',
                        ).format(n.createdAt.toLocal()),
                        style: AppTextStyles.caption,
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 18),
                Text(
                  n.title,
                  style: AppTextStyles.h3.copyWith(fontWeight: FontWeight.w900),
                ),
                const SizedBox(height: 12),
                SelectableText(
                  n.body.isEmpty ? 'No further details.' : n.body,
                  style: AppTextStyles.body.copyWith(height: 1.55),
                ),
                if (NotificationSubject.shows(type, referenceId)) ...[
                  const SizedBox(height: 20),
                  NotificationSubject(type: type, referenceId: referenceId),
                ],
                if (canOpen) ...[
                  const SizedBox(height: 28),
                  SizedBox(
                    height: 50,
                    child: FilledButton.icon(
                      onPressed: _openTarget,
                      icon: const Icon(Icons.arrow_forward_rounded),
                      label: Text(NotificationService.actionLabel(type)),
                    ),
                  ),
                ],
              ],
            ),
    );
  }
}
