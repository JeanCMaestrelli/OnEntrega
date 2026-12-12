package com.onentrega.onentrega_driver

import android.Manifest
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Intent
import android.content.pm.PackageManager
import android.media.AudioAttributes
import android.media.RingtoneManager
import android.net.Uri
import android.os.Build
import android.provider.Settings
import io.flutter.plugin.common.BinaryMessenger
import io.flutter.plugin.common.MethodChannel
import org.json.JSONObject
import java.util.UUID

/** Local notices only. The existing authenticated SignalR connection supplies events. */
class DriverNoticeNotifications(private val activity: MainActivity) {
    private val manager get() = activity.getSystemService(NotificationManager::class.java)
    private val prefs get() = activity.getSharedPreferences("driver_notices", 0)
    private val channelId = "onentrega_operation_v1"
    private val prefix = "onentrega_notice:"
    private val action get() = activity.packageName + ".OPEN_DRIVER_NOTICE"
    private var bridge: MethodChannel? = null
    private var ready = false
    private var pendingTap: String? = null
    private var permissionReply: MethodChannel.Result? = null
    private val permissionCode = 8461

    fun attach(messenger: BinaryMessenger) {
        bridge = MethodChannel(messenger, "com.onentrega/driver_notices").also { channel ->
            channel.setMethodCallHandler { call, result ->
                try {
                    when (call.method) {
                        "initialize" -> {
                            createChannel()
                            ready = true
                            val response = status().toMutableMap()
                            pendingTap?.let { response["tap"] = it }
                            pendingTap = null
                            result.success(response)
                        }
                        "status" -> result.success(status())
                        "setScope" -> {
                            val scope = call.argument<String>("scope")
                            if (scope != prefs.getString("scope", null)) {
                                clearNotices()
                                prefs.edit().putString("scope", scope).apply()
                            }
                            result.success(null)
                        }
                        "show" -> result.success(show(call.argument("scope"), call.argument("key"),
                            call.argument("payload"), call.argument("title"), call.argument("body")))
                        "setEnabled" -> {
                            val enabled = call.argument<Boolean>("enabled") == true
                            prefs.edit().putBoolean("enabled", enabled).apply()
                            if (!enabled) clearNotices()
                            result.success(status())
                        }
                        "requestPermission" -> {
                            if (Build.VERSION.SDK_INT >= 33 && !permitted()) {
                                if (permissionReply != null) result.success(status())
                                else {
                                    permissionReply = result
                                    activity.requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), permissionCode)
                                }
                            } else result.success(status())
                        }
                        "openSettings" -> {
                            val intent = if (Build.VERSION.SDK_INT >= 26) Intent(Settings.ACTION_CHANNEL_NOTIFICATION_SETTINGS)
                                .putExtra(Settings.EXTRA_APP_PACKAGE, activity.packageName)
                                .putExtra(Settings.EXTRA_CHANNEL_ID, channelId)
                            else Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:" + activity.packageName))
                            activity.startActivity(intent)
                            result.success(null)
                        }
                        else -> result.notImplemented()
                    }
                } catch (_: Exception) { result.error("notice_unavailable", "Não foi possível atualizar os avisos do Android.", null) }
            }
        }
    }
    private fun createChannel() {
        if (Build.VERSION.SDK_INT >= 26) {
            val channel = NotificationChannel(channelId, "Avisos da Operação", NotificationManager.IMPORTANCE_HIGH)
            channel.description = "Novas atribuições, retiradas e mudanças no itinerário."
            channel.setSound(RingtoneManager.getDefaultUri(RingtoneManager.TYPE_NOTIFICATION),
                AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_NOTIFICATION).build())
            manager.createNotificationChannel(channel)
        }
    }
    private fun permitted() = (Build.VERSION.SDK_INT < 33 ||
        activity.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED) &&
        (Build.VERSION.SDK_INT < 24 || manager.areNotificationsEnabled())
    private fun channelAllowed() = Build.VERSION.SDK_INT < 26 ||
        manager.getNotificationChannel(channelId)?.importance != NotificationManager.IMPORTANCE_NONE
    private fun active() = manager.activeNotifications.filter { it.tag?.startsWith(prefix) == true }
    private fun status(): Map<String, Any> = mapOf("supported" to true, "enabled" to prefs.getBoolean("enabled", true),
        "allowed" to permitted(), "channelAllowed" to channelAllowed(), "activeCount" to active().size)
    private fun scope(payload: JSONObject): String = listOf("recipientUserId", "tenantId", "unitId", "shiftId")
        .joinToString("/") { payload.getString(it) }
    private fun valid(payload: JSONObject): Boolean {
        val identifier = Regex("^[a-zA-Z0-9_-]{1,64}$")
        return listOf("id", "recipientUserId", "tenantId", "unitId", "shiftId").all { identifier.matches(payload.optString(it)) } &&
            payload.optString("kind") in listOf("assigned", "withdrawn", "itinerary_reordered")
    }
    private fun clearNotices() {
        active().forEach { manager.cancel(it.tag, it.id) }
        val editor = prefs.edit()
        prefs.all.keys.filter { it.startsWith("tap.") || it.startsWith("tag.") }.forEach { editor.remove(it) }
        editor.apply()
        pendingTap = null
    }
    private fun show(scope: String?, key: String?, raw: String?, title: String?, body: String?): Boolean {
        if (scope == null || scope != prefs.getString("scope", null) || !prefs.getBoolean("enabled", true) ||
            !permitted() || !channelAllowed() || raw == null || raw.length > 4096 || key == null ||
            !Regex("^[a-zA-Z0-9_-]{1,64}$").matches(key) || title == null || title.length > 80 || body == null || body.length > 240) return false
        val payload = JSONObject(raw)
        if (!valid(payload) || scope(payload) != scope) return false
        createChannel()
        val tag = prefix + scope + ":" + key
        // Remove dismissed notices and their one-use tap tokens. Leave the GPS service notification alone.
        val activeTags = active().map { it.tag }.toSet()
        val editor = prefs.edit()
        prefs.all.filterKeys { it.startsWith("tag.") }.forEach { (stored, nonce) ->
            if (stored.removePrefix("tag.") !in activeTags || stored == "tag.$tag") {
                editor.remove(stored).remove("tap.$nonce")
            }
        }
        active().sortedBy { it.postTime }.take((active().size - 19).coerceAtLeast(0)).forEach {
            manager.cancel(it.tag, it.id)
            prefs.getString("tag.${it.tag}", null)?.let { nonce -> editor.remove("tap.$nonce") }
            editor.remove("tag.${it.tag}")
        }
        val nonce = UUID.randomUUID().toString()
        editor.putString("tap.$nonce", raw).putString("tag.$tag", nonce).apply()
        val intent = Intent(activity, MainActivity::class.java).setAction(action)
            .setData(Uri.parse("onentrega-notice://$nonce")).putExtra("notice_nonce", nonce)
            .addFlags(Intent.FLAG_ACTIVITY_CLEAR_TOP or Intent.FLAG_ACTIVITY_SINGLE_TOP)
        val tap = PendingIntent.getActivity(activity, 0, intent, PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE)
        val builder = if (Build.VERSION.SDK_INT >= 26) Notification.Builder(activity, channelId) else Notification.Builder(activity)
        builder.setSmallIcon(R.drawable.ic_driver_notice).setContentTitle(title).setContentText(body)
            .setStyle(Notification.BigTextStyle().bigText(body)).setContentIntent(tap).setAutoCancel(true)
            .setCategory(Notification.CATEGORY_EVENT).setVisibility(Notification.VISIBILITY_PRIVATE)
            .setColor(0xFF145343.toInt()).setShowWhen(true)
        if (Build.VERSION.SDK_INT >= 26) builder.setTimeoutAfter(30 * 60 * 1000L)
        else builder.setSound(RingtoneManager.getDefaultUri(RingtoneManager.TYPE_NOTIFICATION)).setPriority(Notification.PRIORITY_HIGH)
        manager.notify(tag, 1, builder.build())
        return true
    }
    fun acceptIntent(intent: Intent?) {
        if (intent?.action != action) return
        val nonce = intent.getStringExtra("notice_nonce") ?: return
        val raw = prefs.getString("tap.$nonce", null) ?: return
        prefs.edit().remove("tap.$nonce").apply()
        try {
            val payload = JSONObject(raw)
            if (!valid(payload) || scope(payload) != prefs.getString("scope", null)) return
            if (ready) bridge?.invokeMethod("noticeTapped", raw) else pendingTap = raw
        } catch (_: Exception) { /* Ignore stale or forged intents. */ }
    }
    fun permissionResult(code: Int) {
        if (code != permissionCode) return
        permissionReply?.success(status())
        permissionReply = null
    }
    fun dispose() {
        permissionReply?.success(status())
        permissionReply = null
        ready = false
        bridge?.setMethodCallHandler(null)
        bridge = null
    }
}
