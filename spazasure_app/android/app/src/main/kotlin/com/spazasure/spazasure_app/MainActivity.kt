package com.spazasure.spazasure_app

import android.app.NotificationChannel
import android.app.NotificationManager
import android.content.Context
import android.content.Intent
import android.media.AudioAttributes
import android.media.AudioManager
import android.media.RingtoneManager
import android.os.Build
import android.os.Bundle
import android.os.VibrationEffect
import android.os.Vibrator
import android.os.VibratorManager
import android.provider.Settings
import org.json.JSONObject
import io.flutter.embedding.android.FlutterActivity
import io.flutter.embedding.engine.FlutterEngine
import io.flutter.plugin.common.MethodChannel

class MainActivity : FlutterActivity() {
    companion object {
        /**
         * Matches default_notification_channel_id in AndroidManifest.xml and the channel the
         * backend sends to (PushSender.cs). Android never lets an app change a channel's sound or
         * vibration once it exists, so turning vibration on needed a new id ("_v2").
         */
        const val CHANNEL_ID = "spazasure_alerts_v2"
        private const val OLD_CHANNEL_ID = "spazasure_alerts"
        private val VIBRATION = longArrayOf(0, 300, 150, 300)
        private val PUSH_KEYS = listOf("type", "referenceId", "notificationId")
    }

    private var huaweiChannel: MethodChannel? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        createNotificationChannel()
    }

    override fun configureFlutterEngine(flutterEngine: FlutterEngine) {
        super.configureFlutterEngine(flutterEngine)
        // The in-app pop-up (app open) asks for the same tone and buzz a push gives
        MethodChannel(flutterEngine.dartExecutor.binaryMessenger, "spazasure/alerts")
            .setMethodCallHandler { call, result ->
                when (call.method) {
                    "play" -> {
                        // The shop's in-app choices (Profile > Notifications), on by default
                        playAlert(
                            sound = call.argument<Boolean>("sound") ?: true,
                            vibrate = call.argument<Boolean>("vibrate") ?: true,
                        )
                        result.success(null)
                    }
                    "openSettings" -> {
                        openNotificationSettings()
                        result.success(null)
                    }
                    else -> result.notImplemented()
                }
            }

        if (HuaweiPush.SUPPORTED) configureHuaweiPush(flutterEngine)
    }

    /**
     * Huawei Push Kit (AppGallery build only): the push token, and the data of a push the person
     * tapped, which Huawei hands over as extras on the intent that opens the app.
     */
    private fun configureHuaweiPush(flutterEngine: FlutterEngine) {
        huaweiChannel = MethodChannel(flutterEngine.dartExecutor.binaryMessenger, "spazasure/huawei_push")
            .apply {
                setMethodCallHandler { call, result ->
                    when (call.method) {
                        "shouldUse" -> result.success(HuaweiPush.shouldUse(applicationContext))
                        "getToken" -> Thread {
                            val token = try {
                                HuaweiPush.getToken(applicationContext)
                            } catch (e: Exception) {
                                android.util.Log.w("HuaweiPush", "No Huawei push token", e)
                                null
                            }
                            runOnUiThread { result.success(token) }
                        }.start()
                        // The push that opened the app from closed; given out once
                        "takeOpened" -> {
                            result.success(pushData(intent))
                            intent?.let { PUSH_KEYS.forEach(it::removeExtra) }
                        }
                        else -> result.notImplemented()
                    }
                }
            }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        // A push tapped while the app was already running
        val data = if (HuaweiPush.SUPPORTED) pushData(intent) else null
        if (data != null) huaweiChannel?.invokeMethod("opened", data)
    }

    /** The push's type, referenceId and notificationId, when the intent came from a tapped push. */
    private fun pushData(intent: Intent?): Map<String, String>? {
        val extras = intent?.extras ?: return null
        val data = PUSH_KEYS.mapNotNull { key -> extras.getString(key)?.let { key to it } }.toMap()
        if (data.containsKey("type")) return data
        // Some HMS versions pass the push's data as one JSON string
        for (key in extras.keySet()) {
            val text = extras.getString(key) ?: continue
            if (!text.startsWith("{")) continue
            val json = runCatching { JSONObject(text) }.getOrNull() ?: continue
            if (json.has("type")) return PUSH_KEYS.filter(json::has).associateWith(json::getString)
        }
        return null
    }

    /** High-importance channel: pushes pop up on screen, play the notification tone and vibrate. */
    private fun createNotificationChannel() {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.O) return
        val manager = getSystemService(NotificationManager::class.java)
        val channel = NotificationChannel(
            CHANNEL_ID,
            "Orders and account alerts",
            NotificationManager.IMPORTANCE_HIGH,
        ).apply {
            description = "New orders, deliveries, payments and account updates"
            enableVibration(true)
            vibrationPattern = VIBRATION
            setSound(
                RingtoneManager.getDefaultUri(RingtoneManager.TYPE_NOTIFICATION),
                AudioAttributes.Builder()
                    .setUsage(AudioAttributes.USAGE_NOTIFICATION)
                    .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION)
                    .build(),
            )
            enableLights(true)
        }
        manager.createNotificationChannel(channel)
        // The old channel had no vibration; remove it so the phone's settings show one channel
        manager.deleteNotificationChannel(OLD_CHANNEL_ID)
    }

    /**
     * The phone's settings for SpazaSure's alerts, where sound and vibration for pushes (app
     * closed) are switched on or off. Android only lets the person change those there.
     */
    private fun openNotificationSettings() {
        val intent = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            Intent(Settings.ACTION_CHANNEL_NOTIFICATION_SETTINGS)
                .putExtra(Settings.EXTRA_APP_PACKAGE, packageName)
                .putExtra(Settings.EXTRA_CHANNEL_ID, CHANNEL_ID)
        } else {
            Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS)
                .setData(android.net.Uri.fromParts("package", packageName, null))
        }
        startActivity(intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    }

    /** Notification tone and a short buzz, respecting the phone's silent and vibrate modes. */
    private fun playAlert(sound: Boolean, vibrate: Boolean) {
        val audio = getSystemService(Context.AUDIO_SERVICE) as AudioManager
        if (sound && audio.ringerMode == AudioManager.RINGER_MODE_NORMAL) {
            RingtoneManager.getRingtone(
                applicationContext,
                RingtoneManager.getDefaultUri(RingtoneManager.TYPE_NOTIFICATION),
            )?.play()
        }
        if (vibrate && audio.ringerMode != AudioManager.RINGER_MODE_SILENT) vibrate()
    }

    private fun vibrate() {
        val vibrator = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            (getSystemService(Context.VIBRATOR_MANAGER_SERVICE) as VibratorManager).defaultVibrator
        } else {
            @Suppress("DEPRECATION")
            getSystemService(Context.VIBRATOR_SERVICE) as Vibrator
        }
        if (!vibrator.hasVibrator()) return
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            vibrator.vibrate(VibrationEffect.createWaveform(VIBRATION, -1))
        } else {
            @Suppress("DEPRECATION")
            vibrator.vibrate(VIBRATION, -1)
        }
    }
}
