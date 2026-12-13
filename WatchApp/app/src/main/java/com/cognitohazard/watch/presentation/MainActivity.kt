package com.cognitohazard.watch.presentation

import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import android.util.Log
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.wear.compose.material3.AppScaffold
import androidx.wear.compose.material3.MaterialTheme
import androidx.wear.compose.material3.ScreenScaffold
import androidx.wear.compose.material3.Text
import androidx.wear.compose.ui.tooling.preview.WearPreviewDevices
import com.cognitohazard.watch.presentation.theme.CognitoHazardWatchCompanionTheme
import com.samsung.android.service.health.tracking.ConnectionListener
import com.samsung.android.service.health.tracking.HealthTracker
import com.samsung.android.service.health.tracking.HealthTrackerException
import com.samsung.android.service.health.tracking.HealthTrackingService
import com.samsung.android.service.health.tracking.data.DataPoint
import com.samsung.android.service.health.tracking.data.HealthTrackerType
import com.samsung.android.service.health.tracking.data.ValueKey

private const val TAG = "CognitoWatch"

// Android 16 (Wear OS 6) replaced BODY_SENSORS with a per-type health permission.
private val HR_PERMISSION =
    if (Build.VERSION.SDK_INT >= 36) "android.permission.health.READ_HEART_RATE"
    else Manifest.permission.BODY_SENSORS

class MainActivity : ComponentActivity() {
    private var status by mutableStateOf("Pornire…")
    private var heartRate by mutableStateOf<Int?>(null)
    private var lastIbi by mutableStateOf<List<Int>>(emptyList())

    private var service: HealthTrackingService? = null
    private var tracker: HealthTracker? = null

    private val permissionRequest =
        registerForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
            if (granted) connect() else status = "Permisiune refuzată pentru senzori"
        }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        // With the screen off the SDK batches data instead of sending it every second.
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        setContent { HeartRateScreen(status, heartRate, lastIbi) }

        if (checkSelfPermission(HR_PERMISSION) == PackageManager.PERMISSION_GRANTED) connect()
        else permissionRequest.launch(HR_PERMISSION)
    }

    override fun onDestroy() {
        tracker?.unsetEventListener()
        service?.disconnectService()
        super.onDestroy()
    }

    private fun connect() {
        status = "Conectare la Health Sensor Service…"
        service = HealthTrackingService(connectionListener, applicationContext).also { it.connectService() }
    }

    private val connectionListener = object : ConnectionListener {
        override fun onConnectionSuccess() {
            val supported = service!!.trackingCapability.supportHealthTrackerTypes
            Log.i(TAG, "Supported trackers: $supported")
            if (HealthTrackerType.HEART_RATE_CONTINUOUS !in supported) {
                runOnUiThread { status = "Ceasul nu suportă HEART_RATE_CONTINUOUS" }
                return
            }
            tracker = service!!.getHealthTracker(HealthTrackerType.HEART_RATE_CONTINUOUS)
                .also { it.setEventListener(trackerListener) }
            runOnUiThread { status = "Se măsoară" }
        }

        override fun onConnectionEnded() {
            runOnUiThread { status = "Conexiune încheiată" }
        }

        override fun onConnectionFailed(e: HealthTrackerException) {
            Log.e(TAG, "Connection failed, code ${e.errorCode}", e)
            // e.g. Health Platform missing or outdated: the SDK can open the store to fix it.
            if (e.hasResolution()) e.resolve(this@MainActivity)
            runOnUiThread {
                status = "Conectare eșuată (cod ${e.errorCode}). Pe emulator e normal."
            }
        }
    }

    private val trackerListener = object : HealthTracker.TrackerEventListener {
        override fun onDataReceived(points: List<DataPoint>) {
            for (p in points) {
                val hr = p.getValue(ValueKey.HeartRateSet.HEART_RATE)
                val hrStatus = p.getValue(ValueKey.HeartRateSet.HEART_RATE_STATUS)
                // IBI arrives only on the first point of each batch; the others carry null/empty.
                val ibi = p.getValue(ValueKey.HeartRateSet.IBI_LIST).orEmpty()
                val ibiStatus = p.getValue(ValueKey.HeartRateSet.IBI_STATUS_LIST).orEmpty()
                Log.d(TAG, "t=${p.timestamp} hr=$hr status=$hrStatus ibi=$ibi ibiStatus=$ibiStatus")
                runOnUiThread {
                    // Status 1 = valid reading; -3 = watch not worn.
                    heartRate = if (hrStatus == 1) hr else null
                    status = if (hrStatus == -3) "Ceasul nu e purtat" else "Se măsoară (status $hrStatus)"
                    if (ibi.isNotEmpty()) lastIbi = ibi
                }
            }
        }

        override fun onFlushCompleted() {}

        override fun onError(error: HealthTracker.TrackerError) {
            Log.e(TAG, "Tracker error: $error")
            runOnUiThread {
                status = when (error) {
                    HealthTracker.TrackerError.PERMISSION_ERROR -> "Lipsește permisiunea pentru senzori"
                    HealthTracker.TrackerError.SDK_POLICY_ERROR -> "SDK_POLICY_ERROR: pornește developer mode în Health Sensor Service"
                }
            }
        }
    }
}

@Composable
fun HeartRateScreen(status: String, heartRate: Int?, lastIbi: List<Int>) {
    CognitoHazardWatchCompanionTheme {
        AppScaffold {
            ScreenScaffold {
                Column(
                    modifier = Modifier.fillMaxSize().padding(16.dp),
                    verticalArrangement = Arrangement.Center,
                    horizontalAlignment = Alignment.CenterHorizontally,
                ) {
                    Text(heartRate?.let { "$it bpm" } ?: "-- bpm", style = MaterialTheme.typography.displayMedium)
                    Text("IBI: ${lastIbi.joinToString(" ").ifEmpty { "--" }} ms", textAlign = TextAlign.Center)
                    Text(status, style = MaterialTheme.typography.bodySmall, textAlign = TextAlign.Center)
                }
            }
        }
    }
}

@WearPreviewDevices
@Composable
fun DefaultPreview() {
    HeartRateScreen("Se măsoară", 72, listOf(812, 805))
}
