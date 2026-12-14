package com.sharannos.customer_mobile

import android.app.Activity
import android.content.ActivityNotFoundException
import android.content.ClipData
import android.content.Intent
import androidx.core.content.FileProvider
import io.flutter.embedding.android.FlutterActivity
import io.flutter.embedding.engine.FlutterEngine
import io.flutter.plugin.common.MethodCall
import io.flutter.plugin.common.MethodChannel
import java.io.File

class MainActivity : FlutterActivity() {
    private var pendingDownload: MethodChannel.Result? = null
    private var pendingBytes: ByteArray? = null
    private val savePdfRequest = 7104

    override fun configureFlutterEngine(flutterEngine: FlutterEngine) {
        super.configureFlutterEngine(flutterEngine)
        MethodChannel(flutterEngine.dartExecutor.binaryMessenger,
            "com.sharannos.customer_mobile/invoices").setMethodCallHandler { call, result ->
            when (call.method) {
                "openPdf", "downloadPdf" -> handlePdf(call, result)
                else -> result.notImplemented()
            }
        }
    }

    private fun handlePdf(call: MethodCall, result: MethodChannel.Result) {
        val bytes = call.argument<ByteArray>("bytes")
        val name = call.argument<String>("fileName")
        if (bytes == null || bytes.size < 5 || bytes.size > 20 * 1024 * 1024 ||
            !bytes.copyOfRange(0, 5).contentEquals("%PDF-".toByteArray()) ||
            name == null || !Regex("[A-Za-z0-9_-]{1,180}\\.pdf").matches(name)) {
            result.error("INVALID_PDF", "Invalid PDF document.", null)
            return
        }
        try {
            if (call.method == "openPdf") {
                val directory = File(cacheDir, "demo_invoices")
                if (!directory.exists() && !directory.mkdirs()) {
                    throw java.io.IOException("Cannot prepare invoice cache")
                }
                val file = File(directory, name)
                file.writeBytes(bytes)
                val uri = FileProvider.getUriForFile(this, "$packageName.demo_invoices", file)
                val intent = Intent(Intent.ACTION_VIEW).apply {
                    setDataAndType(uri, "application/pdf")
                    addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
                    clipData = ClipData.newRawUri("Demo invoice", uri)
                }
                if (intent.resolveActivity(packageManager) == null) {
                    result.error("PDF_VIEWER_UNAVAILABLE", "No PDF reader is installed.", null)
                    return
                }
                startActivity(intent)
                result.success(null)
            } else {
                if (pendingDownload != null) {
                    result.error("PDF_SAVE_BUSY", "A save operation is already open.", null)
                    return
                }
                // The user chooses Downloads or another accessible destination.
                // SAF requires no broad storage permissions and handles collisions.
                val intent = Intent(Intent.ACTION_CREATE_DOCUMENT).apply {
                    addCategory(Intent.CATEGORY_OPENABLE)
                    type = "application/pdf"
                    putExtra(Intent.EXTRA_TITLE, name)
                }
                pendingDownload = result
                pendingBytes = bytes
                startActivityForResult(intent, savePdfRequest)
            }
        } catch (_: ActivityNotFoundException) {
            clearPending()
            result.error("PDF_VIEWER_UNAVAILABLE", "No compatible document app is installed.", null)
        } catch (_: Exception) {
            clearPending()
            result.error("PDF_IO_FAILED", "Could not open or save the PDF.", null)
        }
    }

    @Deprecated("Used for the scoped system document picker")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        if (requestCode != savePdfRequest) {
            super.onActivityResult(requestCode, resultCode, data)
            return
        }
        val result = pendingDownload ?: return
        val bytes = pendingBytes
        clearPending()
        val uri = data?.data
        if (resultCode != Activity.RESULT_OK || uri == null || bytes == null) {
            result.success(null)
            return
        }
        try {
            val stream = contentResolver.openOutputStream(uri, "w")
                ?: throw java.io.IOException("Cannot open destination")
            stream.use { it.write(bytes) }
            result.success(uri.toString())
        } catch (_: Exception) {
            result.error("PDF_IO_FAILED", "Could not save the PDF to the selected location.", null)
        }
    }

    private fun clearPending() {
        pendingDownload = null
        pendingBytes = null
    }
}
