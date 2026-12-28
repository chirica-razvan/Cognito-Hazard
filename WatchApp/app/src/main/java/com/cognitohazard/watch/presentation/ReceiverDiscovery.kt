package com.cognitohazard.watch.presentation

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.net.wifi.WifiManager
import android.util.Log
import org.json.JSONObject
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import kotlin.concurrent.thread

/**
 * Finds the Unity receiver: Unity broadcasts {"app":"CognitoHazard","port":9050} every second,
 * the sender's IP comes from the packet itself. Also forces Wi-Fi on, because Wear OS otherwise
 * routes traffic over the phone's Bluetooth link, which can't reach the lab LAN.
 */
class ReceiverDiscovery(
    context: Context,
    private val beaconPort: Int,
    private val onWifi: (Network) -> Unit,
    private val onBeacon: (InetAddress, Int) -> Unit,
) {
    private val connectivity = context.getSystemService(ConnectivityManager::class.java)
    // Many watches drop broadcast packets in Wi-Fi power save unless a multicast lock is held.
    private val multicastLock = context.getSystemService(WifiManager::class.java)
        .createMulticastLock("CognitoWatch").apply { setReferenceCounted(false) }
    @Volatile private var socket: DatagramSocket? = null

    private val callback = object : ConnectivityManager.NetworkCallback() {
        override fun onAvailable(network: Network) {
            Log.i("CognitoWatch", "Wi-Fi available: $network")
            onWifi(network)
            listen(network)
        }
    }

    fun start() {
        multicastLock.acquire()
        val request = NetworkRequest.Builder()
            .addTransportType(NetworkCapabilities.TRANSPORT_WIFI)
            .removeCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET) // lab LAN or hotspot may have no internet
            .build()
        connectivity.requestNetwork(request, callback)
    }

    private fun listen(network: Network) {
        socket?.close()
        val s = DatagramSocket(null).apply {
            reuseAddress = true
            broadcast = true
            bind(InetSocketAddress(beaconPort))
        }
        network.bindSocket(s)
        socket = s
        thread(isDaemon = true, name = "beacon-listener") {
            val buf = ByteArray(512)
            while (!s.isClosed) {
                try {
                    val packet = DatagramPacket(buf, buf.size)
                    s.receive(packet)
                    val json = JSONObject(String(packet.data, 0, packet.length))
                    if (json.optString("app") == "CognitoHazard") onBeacon(packet.address, json.getInt("port"))
                } catch (e: Exception) {
                    if (!s.isClosed) Log.w("CognitoWatch", "Bad beacon: $e")
                }
            }
        }
    }

    fun stop() {
        connectivity.unregisterNetworkCallback(callback)
        socket?.close()
        multicastLock.release()
    }
}
