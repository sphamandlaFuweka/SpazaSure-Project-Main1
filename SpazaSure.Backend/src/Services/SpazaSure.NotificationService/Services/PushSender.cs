using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;
using Microsoft.EntityFrameworkCore;
using SpazaSure.NotificationService.Data;

namespace SpazaSure.NotificationService.Services;

/// <summary>
/// Sends phone notifications through Firebase Cloud Messaging, and to Huawei phones without
/// Google services through Huawei Push Kit (<see cref="HuaweiPushSender"/>). Firebase needs the
/// service account key file at Firebase:CredentialsPath; without it Firebase push is off and
/// in-app notifications keep working as before.
/// </summary>
public sealed class PushSender
{
    /// <summary>
    /// Android channel created by the app (MainActivity.kt) so pushes pop up on screen, play a tone
    /// and vibrate. App versions before 1.0.15 only have "spazasure_alerts"; Android then shows
    /// the push in its default channel instead.
    /// </summary>
    private const string AndroidChannelId = "spazasure_alerts_v2";

    /// <summary>DeviceToken.Platform of a phone registered through Huawei Push Kit.</summary>
    public const string HuaweiPlatform = "huawei";

    private readonly FirebaseMessaging? _messaging;
    private readonly HuaweiPushSender _huawei;
    private readonly ILogger<PushSender> _logger;

    public PushSender(IConfiguration config, HuaweiPushSender huawei, ILogger<PushSender> logger)
    {
        _huawei = huawei;
        _logger = logger;
        var path = config["Firebase:CredentialsPath"];
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            _logger.LogWarning("Push notifications are off: no Firebase service account key at '{Path}'.", path);
            return;
        }
        try
        {
            var app = FirebaseApp.DefaultInstance ?? FirebaseApp.Create(new AppOptions
            {
                Credential = GoogleCredential.FromFile(path),
            });
            _messaging = FirebaseMessaging.GetMessaging(app);
            _logger.LogInformation("Push notifications are on (Firebase project {Project}).", app.Options.ProjectId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Push notifications are off: the Firebase service account key could not be loaded.");
        }
    }

    public bool Enabled => _messaging is not null || _huawei.Enabled;

    /// <summary>
    /// Sends to every phone the user is signed in on, and forgets phones Firebase or Huawei say
    /// are gone. Returns true when it reached at least one phone.
    /// </summary>
    public async Task<bool> SendAsync(NotificationDbContext db, string userId, string title, string body,
        string type, string? referenceId, bool highPriority, CancellationToken ct = default, string? notificationId = null)
    {
        if (!Enabled) return false;

        var devices = await db.DeviceTokens.Where(d => d.UserId == userId)
            .Select(d => new { d.Token, d.Platform }).ToListAsync(ct);
        if (devices.Count == 0) return false;

        var data = new Dictionary<string, string>
        {
            ["type"] = type,
            ["referenceId"] = referenceId ?? "",
            // So a tap opens this exact notification in the app
            ["notificationId"] = notificationId ?? "",
        };

        var huaweiTokens = devices.Where(d => d.Platform == HuaweiPlatform).Select(d => d.Token).ToList();
        var firebaseTokens = devices.Where(d => d.Platform != HuaweiPlatform).Select(d => d.Token).ToList();

        // Both run even if one fails, so one service being down doesn't stop the other
        var huaweiSent = await SendHuaweiAsync(db, userId, huaweiTokens, title, body, data, ct);
        var firebaseSent = await SendFirebaseAsync(db, userId, firebaseTokens, title, body, data, highPriority, ct);
        return huaweiSent || firebaseSent;
    }

    private async Task<bool> SendHuaweiAsync(NotificationDbContext db, string userId, List<string> tokens,
        string title, string body, Dictionary<string, string> data, CancellationToken ct)
    {
        if (!_huawei.Enabled || tokens.Count == 0) return false;
        try
        {
            var result = await _huawei.SendAsync(tokens, title, body, data, AndroidChannelId, ct);
            if (result.DeadTokens.Count > 0)
            {
                var dead = result.DeadTokens.ToList();
                await db.DeviceTokens.Where(d => dead.Contains(d.Token)).ExecuteDeleteAsync(ct);
                _logger.LogWarning("Huawei push to {UserId}: {Removed} dead tokens removed.", userId, dead.Count);
            }
            return result.Delivered > 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Huawei push to {UserId} failed.", userId);
            return false;
        }
    }

    private async Task<bool> SendFirebaseAsync(NotificationDbContext db, string userId, List<string> tokens,
        string title, string body, Dictionary<string, string> data, bool highPriority, CancellationToken ct)
    {
        if (_messaging is null || tokens.Count == 0) return false;

        var message = new MulticastMessage
        {
            Tokens = tokens,
            Notification = new FirebaseAdmin.Messaging.Notification { Title = title, Body = body },
            Data = data,
            Android = new AndroidConfig
            {
                Priority = Priority.High,
                Notification = new AndroidNotification
                {
                    ChannelId = AndroidChannelId,
                    Color = "#25449A",
                    Sound = "default",
                    // Phones older than Android 8 take sound and vibration from the push itself
                    DefaultVibrateTimings = true,
                    Priority = highPriority ? NotificationPriority.MAX : NotificationPriority.HIGH,
                },
            },
            // Without a sound iOS delivers the push silently
            Apns = new ApnsConfig { Aps = new Aps { Sound = "default" } },
        };

        try
        {
            var result = await _messaging.SendEachForMulticastAsync(message, ct);
            if (result.FailureCount == 0) return true;

            // Uninstalled apps and signed-out phones: stop sending to them
            var dead = new List<string>();
            for (var i = 0; i < result.Responses.Count; i++)
            {
                var error = result.Responses[i].Exception?.MessagingErrorCode;
                if (error is MessagingErrorCode.Unregistered or MessagingErrorCode.InvalidArgument or MessagingErrorCode.SenderIdMismatch)
                    dead.Add(tokens[i]);
            }
            if (dead.Count > 0)
                await db.DeviceTokens.Where(d => dead.Contains(d.Token)).ExecuteDeleteAsync(ct);
            _logger.LogWarning("Push to {UserId}: {Failed} of {Total} failed ({Removed} dead tokens removed).",
                userId, result.FailureCount, tokens.Count, dead.Count);
            return result.SuccessCount > 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Push to {UserId} failed.", userId);
            return false;
        }
    }
}
