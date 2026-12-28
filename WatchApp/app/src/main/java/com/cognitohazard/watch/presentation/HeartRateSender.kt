package com.cognitohazard.watch.presentation

import android.net.Network
import android.util.Log
import org.json.JSONArray
import org.json.JSONObject
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetSocketAddress
import java.util.concurrent.Executors

/** Sends one JSON datagram per heart rate reading; networking stays off the main thread. */
class HeartRateSender(@Volatile var target: InetSocketAddress?, private val source: String) {
    private val executor = Executors.newSingleThreadExecutor()
    private var socket = DatagramSocket()
    private var seq = 0L

    /** Routes packets over this network (Wi-Fi) instead of the watch's default route. */
    fun useNetwork(network: Network) = executor.execute {
        socket.close()
        socket = DatagramSocket().also(network::bindSocket)
    }

    fun send(watchTimeMs: Long, hr: Int?, hrStatus: Int?, ibi: List<Int>, ibiStatus: List<Int>) {
        val json = JSONObject()
            .put("seq", seq++) // gaps tell the receiver how many packets were lost
            .put("src", source) // "watch" or "demo": synthetic data must never pass as real
            .put("t", watchTimeMs)
            .putOpt("hr", hr) // missing keys rather than null: Unity's JsonUtility can't read null ints
            .putOpt("hrStatus", hrStatus)
            .put("ibi", JSONArray(ibi))
            .put("ibiStatus", JSONArray(ibiStatus))
            .toString()
        executor.execute {
            val to = target ?: return@execute // receiver not found yet
            try {
                val bytes = json.toByteArray()
                socket.send(DatagramPacket(bytes, bytes.size, to))
            } catch (e: Exception) {
                Log.w("CognitoWatch", "UDP send failed: $e")
            }
        }
    }

    fun close() {
        executor.execute { socket.close() }
        executor.shutdown()
    }
}
