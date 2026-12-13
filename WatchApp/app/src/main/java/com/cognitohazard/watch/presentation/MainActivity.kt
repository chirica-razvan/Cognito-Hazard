package com.cognitohazard.watch.presentation

import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.util.Log
import android.view.WindowManager
import androidx.core.content.edit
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
import java.net.InetSocketAddress

private const val TAG = "CognitoWatch"

// Unity broadcasts its beacon here; the data port comes inside the beacon.
private const val BEACON_PORT = 9051
// The emulator can't receive LAN broadcasts, but always sees the host PC at 10.0.2.2.
private val EMULATOR_TARGET = InetSocketAddress("10.0.2.2", 9050)
private const val BEACON_TIMEOUT_MS = 5_000

// Synthetic data only ever runs on the emulator, so a real session can't be polluted with fake values.
private val IS_EMULATOR = Build.HARDWARE == "ranchu" || Build.HARDWARE == "goldfish"

// Android 16 (Wear OS 6) replaced BODY_SENSORS with a per-type health permission.
private val HR_PERMISSION =
    if (Build.VERSION.SDK_INT >= 36) "android.permission.health.READ_HEART_RATE"
    else Manifest.permission.BODY_SENSORS

// Android 17 blocks traffic to LAN addresses (sendto EPERM) unless this runtime permission is granted.
private const val LOCAL_NETWORK_PERMISSION = "android.permission.ACCESS_LOCAL_NETWORK"

private val PERMISSIONS = listOfNotNull(
    HR_PERMISSION.takeUnless { IS_EMULATOR },
    LOCAL_NETWORK_PERMISSION.takeIf { Build.VERSION.SDK_INT >= 37 },
)

class MainActivity : ComponentActivity() {
    private var status by mutableStateOf("Pornire…")
    private var heartRate by mutableStateOf<Int?>(null)
    private var lastIbi by mutableStateOf<List<Int>>(emptyList())
    private var receiver by mutableStateOf("Caut receptorul…")

    private var service: HealthTrackingService? = null
    private var tracker: HealthTracker? = null
    private lateinit var sender: HeartRateSender
    private var discovery: ReceiverDiscovery? = null
    @Volatile private var lastBeaconMs = 0L
    private val handler = Handler(Looper.getMainLooper())
    private val prefs by lazy { getSharedPreferences("receiver", MODE_PRIVATE) }

    private val permissionRequest =
        registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { start() }

    private fun granted(permission: String) =
        checkSelfPermission(permission) == PackageManager.PERMISSION_GRANTED

    private fun start() {
        if (!IS_EMULATOR) startDiscovery()
        when {
            Build.VERSION.SDK_INT >= 37 && !granted(LOCAL_NETWORK_PERMISSION) ->
                status = "Permisiune refuzată pentru rețeaua locală"
            IS_EMULATOR -> startDemo()
            granted(HR_PERMISSION) -> connect()
            else -> status = "Permisiune refuzată pentru senzori"
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        // With the screen off the SDK batches data instead of sending it every second.
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        setContent { HeartRateScreen(status, heartRate, lastIbi, receiver) }

        if (IS_EMULATOR) {
            sender = HeartRateSender(EMULATOR_TARGET, source = "demo")
            receiver = "→ 10.0.2.2:${EMULATOR_TARGET.port} (emulator)"
        } else {
            // Start with the last receiver found, so data flows before the first beacon arrives.
            val saved = prefs.getString("host", null)?.let { InetSocketAddress(it, prefs.getInt("port", 9050)) }
            sender = HeartRateSender(saved, source = "watch")
            if (saved != null) receiver = "→ ${saved.hostString}:${saved.port} (salvat)"
        }

        val missing = PERMISSIONS.filterNot(::granted)
        if (missing.isEmpty()) start() else permissionRequest.launch(missing.toTypedArray())
    }

    override fun onDestroy() {
        tracker?.unsetEventListener()
        service?.disconnectService()
        handler.removeCallbacksAndMessages(null)
        discovery?.stop()
        sender.close()
        super.onDestroy()
    }

    private fun startDiscovery() {
        discovery = ReceiverDiscovery(
            this,
            BEACON_PORT,
            onWifi = sender::useNetwork,
            onBeacon = { address, port ->
                lastBeaconMs = System.currentTimeMillis()
                val found = InetSocketAddress(address, port)
                if (found != sender.target) {
                    sender.target = found
                    prefs.edit { putString("host", address.hostAddress).putInt("port", port) }
                }
            },
        ).also { it.start() }

        // Refresh the receiver line once a second so a lost beacon is visible to the operator.
        handler.post(object : Runnable {
            override fun run() {
                val t = sender.target
                val beaconAge = System.currentTimeMillis() - lastBeaconMs
                receiver = when {
                    t == null -> "Caut receptorul…"
                    beaconAge < BEACON_TIMEOUT_MS -> "→ ${t.hostString}:${t.port}"
                    else -> "→ ${t.hostString}:${t.port} (fără beacon)"
                }
                handler.postDelayed(this, 1000)
            }
        })
    }

    /** Emulator only: 1 Hz synthetic heart rate drifting 62-78 bpm, so the Unity side can be tested at home. */
    private fun startDemo() {
        status = "DEMO: puls sintetic"
        val start = System.currentTimeMillis()
        val tick = object : Runnable {
            override fun run() {
                val now = System.currentTimeMillis()
                val hr = (70 + 8 * Math.sin((now - start) / 20_000.0 * 2 * Math.PI) + (-2..2).random()).toInt()
                val ibi = listOf(60_000 / hr)
                sender.send(now, hr, 1, ibi, listOf(0))
                heartRate = hr
                lastIbi = ibi
                handler.postDelayed(this, 1000)
            }
        }
        handler.post(tick)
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
                status = "Conectare eșuată (cod ${e.errorCode})"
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
                sender.send(p.timestamp, hr, hrStatus, ibi, ibiStatus)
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
fun HeartRateScreen(status: String, heartRate: Int?, lastIbi: List<Int>, receiver: String) {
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
                    Text(receiver, style = MaterialTheme.typography.bodySmall, textAlign = TextAlign.Center)
                }
            }
        }
    }
}

@WearPreviewDevices
@Composable
fun DefaultPreview() {
    HeartRateScreen("Se măsoară", 72, listOf(812, 805), "→ 192.168.1.20:9050")
}
