using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;
using Microsoft.EntityFrameworkCore;
using SpazaSure.NotificationService.Data;

namespace SpazaSure.NotificationService.Services;

/// <summary>
/// Sends phone notifications through Firebase Cloud Messaging. Needs the Firebase service
/// account key file at Firebase:CredentialsPath; without it push is off and in-app
/// notifications keep working as before.
/// </summary>
public sealed class PushSender
{
    /// <summary>
    /// Android channel created by the app (MainActivity.kt) so pushes pop up on screen, play a tone
    /// and vibrate. App versions before 1.0.15 only have "spazasure_alerts"; Android then shows
    /// the push in its default channel instead.
    /// </summary>
    private const string AndroidChannelId = "spazasure_alerts_v2";

    private readonly FirebaseMessaging? _messaging;
    private readonly ILogger<PushSender> _logger;

    public PushSender(IConfiguration config, ILogger<PushSender> logger)
    {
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

    public bool Enabled => _messaging is not null;

    /// <summary>
    /// Sends to every phone the user is signed in on, and forgets phones Firebase says are gone.
    /// Returns true when it reached at least one phone.
    /// </summary>
    public async Task<bool> SendAsync(NotificationDbContext db, string userId, string title, string body,
        string type, string? referenceId, bool highPriority, CancellationToken ct = default, string? notificationId = null)
    {
        if (_messaging is null) return false;

        var tokens = await db.DeviceTokens.Where(d => d.UserId == userId).Select(d => d.Token).ToListAsync(ct);
        if (tokens.Count == 0) return false;

        var message = new MulticastMessage
        {
            Tokens = tokens,
            Notification = new FirebaseAdmin.Messaging.Notification { Title = title, Body = body },
            Data = new Dictionary<string, string>
            {
                ["type"] = type,
                ["referenceId"] = referenceId ?? "",
                // So a tap opens this exact notification in the app
                ["notificationId"] = notificationId ?? "",
            },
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
