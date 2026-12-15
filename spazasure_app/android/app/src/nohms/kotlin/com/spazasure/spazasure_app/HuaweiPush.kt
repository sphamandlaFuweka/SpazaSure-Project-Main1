package com.spazasure.spazasure_app

import android.content.Context

/**
 * Stand-in for Huawei Push Kit in every build except the AppGallery one, which compiles
 * src/hms instead (see app/build.gradle.kts). Keeps Huawei's SDK out of the Play Store build.
 */
object HuaweiPush {
    const val SUPPORTED = false

    fun shouldUse(context: Context): Boolean = false

    fun getToken(context: Context): String? = null
}
