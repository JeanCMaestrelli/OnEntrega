package com.onentrega.onentrega_driver

import io.flutter.embedding.android.FlutterActivity
import io.flutter.embedding.engine.FlutterEngine
import android.content.Intent
import android.os.Bundle

class MainActivity : FlutterActivity() {
    private val notices by lazy { DriverNoticeNotifications(this) }
    override fun onCreate(savedInstanceState: Bundle?) {
        notices.acceptIntent(intent)
        super.onCreate(savedInstanceState)
    }
    override fun configureFlutterEngine(flutterEngine: FlutterEngine) {
        super.configureFlutterEngine(flutterEngine)
        notices.attach(flutterEngine.dartExecutor.binaryMessenger)
    }
    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        notices.acceptIntent(intent)
    }
    override fun onRequestPermissionsResult(requestCode: Int, permissions: Array<out String>, grantResults: IntArray) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        notices.permissionResult(requestCode)
    }
    override fun onDestroy() {
        notices.dispose()
        super.onDestroy()
    }
}
