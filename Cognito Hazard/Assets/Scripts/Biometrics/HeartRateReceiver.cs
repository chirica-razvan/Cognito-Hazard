using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

// Primeste pulsul de la aplicatia de ceas (UDP, un JSON pe citire) si anunta in retea unde se afla (beacon broadcast).
// Fiecare pachet e scris imediat in hr_<sesiune>.csv, independent de frame rate; telemetria citeste doar Latest.
public class HeartRateReceiver : MonoBehaviour
{
    [Serializable]
    public class HrPacket
    {
        public long seq = -1;
        public string src = "";
        public long t = -1;          // ora ceasului, ms Unix UTC
        public int hr = -1;          // -1 = lipsa din pachet
        public int hrStatus = int.MinValue;
        public int[] ibi = new int[0];
        public int[] ibiStatus = new int[0];
        [NonSerialized] public DateTime receivedUtc;

        public bool IsValid => hrStatus == 1; // 1 = citire valida; -3 = ceasul nu e purtat
    }

    public static HeartRateReceiver Instance { get; private set; }

    [SerializeField] private int dataPort = 9050;
    [SerializeField] private int beaconPort = 9051;
    [SerializeField] private float beaconInterval = 1f;
    [Tooltip("Dupa cate secunde fara pachete datele sunt considerate vechi (ceas deconectat).")]
    [SerializeField] private float staleAfter = 3f;

    private readonly object latestLock = new object();
    private HrPacket latest;
    private UdpClient dataClient;
    private UdpClient beaconClient;
    private Thread receiveThread;
    private StreamWriter csv;
    private byte[] beacon;
    private float nextBeaconAt;

    public string CsvPath { get; private set; }
    public long PacketsReceived { get; private set; }
    public long PacketsLost { get; private set; }

    public readonly ConcurrentQueue<HrPacket> Pending = new ConcurrentQueue<HrPacket>();

    public HrPacket Latest { get { lock (latestLock) return latest; } }
    public bool IsStale
    {
        get
        {
            var p = Latest;
            return p == null || (DateTime.UtcNow - p.receivedUtc).TotalSeconds > staleAfter;
        }
    }

    private void Awake()
    {
        // Un singur receptor pe toata sesiunea, altfel a doua scena ar incerca sa ocupe acelasi port.
        if (Instance != null) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        string session = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        CsvPath = Path.Combine(Application.persistentDataPath, $"hr_{session}.csv");
        csv = new StreamWriter(CsvPath, false, new UTF8Encoding(false)) { AutoFlush = true }; // flush pe fiecare rand: nu pierdem date la crash
        csv.WriteLine("Receive_Timestamp,Watch_Timestamp_ms,Seq,Source,Heart_Rate_BPM,HR_Status,IBI_ms,IBI_Status");

        dataClient = new UdpClient(dataPort);
        beaconClient = new UdpClient { EnableBroadcast = true };
        beacon = Encoding.UTF8.GetBytes($"{{\"app\":\"CognitoHazard\",\"port\":{dataPort}}}");

        receiveThread = new Thread(ReceiveLoop) { IsBackground = true, Name = "HeartRateReceiver" };
        receiveThread.Start();
        Debug.Log($"[HeartRate] Ascult pe UDP {dataPort}, beacon pe {beaconPort}. CSV: {CsvPath}");
    }

    private void Update()
    {
        if (beaconClient == null || Time.unscaledTime < nextBeaconAt) return;
        nextBeaconAt = Time.unscaledTime + beaconInterval;
        foreach (var address in BroadcastAddresses())
        {
            try { beaconClient.Send(beacon, beacon.Length, new IPEndPoint(address, beaconPort)); }
            catch (SocketException e) { Debug.LogWarning($"[HeartRate] Beacon esuat pe {address}: {e.Message}"); }
        }
    }

    // Windows trimite 255.255.255.255 doar pe placa de retea preferata (poate fi una virtuala, ex. WSL/Hyper-V),
    // asa ca trimitem si pe adresa de broadcast a fiecarei retele IPv4 active (ex. 192.168.1.255).
    private static IEnumerable<IPAddress> BroadcastAddresses()
    {
        yield return IPAddress.Broadcast;
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var u in nic.GetIPProperties().UnicastAddresses)
            {
                if (u.Address.AddressFamily != AddressFamily.InterNetwork || u.IPv4Mask == null) continue;
                byte[] ip = u.Address.GetAddressBytes(), mask = u.IPv4Mask.GetAddressBytes();
                for (int i = 0; i < 4; i++) ip[i] |= (byte)~mask[i];
                yield return new IPAddress(ip);
            }
        }
    }

    private void ReceiveLoop()
    {
        var from = new IPEndPoint(IPAddress.Any, 0);
        long lastSeq = -1;
        while (true)
        {
            byte[] data;
            try { data = dataClient.Receive(ref from); }
            catch (ObjectDisposedException) { return; } // OnDestroy a inchis socket-ul
            catch (SocketException) { if (dataClient == null) return; continue; }

            HrPacket p;
            try { p = Parse(Encoding.UTF8.GetString(data), DateTime.UtcNow); }
            catch (Exception e) { Debug.LogWarning($"[HeartRate] Pachet invalid de la {from}: {e.Message}"); continue; }

            // seq reporneste de la 0 cand aplicatia de ceas e repornita; nu e pierdere.
            if (lastSeq >= 0 && p.seq > lastSeq + 1) PacketsLost += p.seq - lastSeq - 1;
            lastSeq = p.seq;
            PacketsReceived++;

            csv.WriteLine(ToCsvRow(p));
            lock (latestLock) latest = p;
            Pending.Enqueue(p);
        }
    }

    public static HrPacket Parse(string json, DateTime receivedUtc)
    {
        var p = new HrPacket();
        JsonUtility.FromJsonOverwrite(json, p); // campurile lipsa raman la valorile implicite (-1)
        if (p.seq < 0) throw new FormatException("lipseste seq");
        p.receivedUtc = receivedUtc;
        return p;
    }

    public static string ToCsvRow(HrPacket p)
    {
        var c = CultureInfo.InvariantCulture;
        return string.Join(",",
            p.receivedUtc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", c),
            p.t >= 0 ? p.t.ToString(c) : "",
            p.seq.ToString(c),
            p.src,
            p.hr > 0 ? p.hr.ToString(c) : "", // ceasul trimite 0 cand nu are citire; in CSV ramane gol
            p.hrStatus != int.MinValue ? p.hrStatus.ToString(c) : "",
            string.Join(";", p.ibi),
            string.Join(";", p.ibiStatus));
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        var client = dataClient;
        dataClient = null;
        client?.Close(); // deblocheaza Receive din thread
        receiveThread?.Join(500);
        beaconClient?.Close();
        csv?.Dispose();
    }
}
