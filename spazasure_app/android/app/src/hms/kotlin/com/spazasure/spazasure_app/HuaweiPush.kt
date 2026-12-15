package com.spazasure.spazasure_app

import android.content.Context
import android.content.pm.PackageManager
import com.huawei.hms.aaid.HmsInstanceId
import com.huawei.hms.api.ConnectionResult
import com.huawei.hms.api.HuaweiApiAvailability
import org.json.JSONObject

/**
 * Huawei Push Kit, for Huawei phones without Google services. Only the AppGallery build
 * compiles this file (see app/build.gradle.kts); the Play build uses src/nohms instead.
 */
object HuaweiPush {
    const val SUPPORTED = true
    private const val SCOPE = "HCM"

    /** True on a phone with Huawei Mobile Services and no Google Play services. */
    fun shouldUse(context: Context): Boolean =
        !hasGooglePlayServices(context) &&
            HuaweiApiAvailability.getInstance()
                .isHuaweiMobileServicesAvailable(context) == ConnectionResult.SUCCESS

    /** Blocks on the network: call off the main thread. Null when Huawei has none yet. */
    fun getToken(context: Context): String? =
        HmsInstanceId.getInstance(context).getToken(appId(context), SCOPE)?.takeIf { it.isNotEmpty() }

    /** The AppGallery app id, from agconnect-services.json (bundled from src/hms/assets). */
    private fun appId(context: Context): String =
        context.assets.open("agconnect-services.json").use { stream ->
            JSONObject(stream.bufferedReader().readText()).getJSONObject("client").getString("app_id")
        }

    private fun hasGooglePlayServices(context: Context): Boolean =
        try {
            context.packageManager.getApplicationInfo("com.google.android.gms", 0).enabled
        } catch (_: PackageManager.NameNotFoundException) {
            false
        }
}
