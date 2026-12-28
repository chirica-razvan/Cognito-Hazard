using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

public static class SupabaseUploader
{
    [Serializable]
    private class Config
    {
        public string projectUrl = "";
        public string publishableKey = "";
    }

    private static readonly string[] InsertOrder = { "participants", "runs", "trials", "heart_rate" };

    private static string PendingFolder => Path.Combine(SessionRecorder.Folder, "pending");

    public static void Enqueue(DateTime startedAt, Guid runId, Dictionary<string, List<object[]>> rows, Dictionary<string, string> columns)
    {
        try
        {
            Directory.CreateDirectory(PendingFolder);
            for (int i = 0; i < InsertOrder.Length; i++)
            {
                string table = InsertOrder[i];
                if (!rows.TryGetValue(table, out var tableRows)) continue;
                string name = $"{startedAt:yyyyMMddHHmmssfff}_{runId:N}_{i}_{table}.csv";
                File.WriteAllText(Path.Combine(PendingFolder, name), ToCsv(columns[table], tableRows));
            }
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            Debug.LogError($"[Supabase] Nu pot pregati trimiterea: {e.Message}. Datele raman in {SessionRecorder.Folder}");
        }
    }

    public static string ToCsv(string columns, List<object[]> rows) =>
        columns + "\n" + string.Join("\n", rows.Select(r => SessionRecorder.ToCsvRow(r.Select(v => v ?? "NULL").ToArray())));

    public static IEnumerator SendPending()
    {
        if (!Directory.Exists(PendingFolder)) yield break;
        var file = Resources.Load<TextAsset>("supabase");
        var config = file != null ? JsonUtility.FromJson<Config>(file.text) : new Config();
        if (config.projectUrl == "" || config.publishableKey == "")
        {
            Debug.LogWarning("[Supabase] Completeaza projectUrl si publishableKey in Assets/Resources/supabase.json; datele asteapta local.");
            yield break;
        }
        if (config.publishableKey.StartsWith("sb_secret_"))
        {
            Debug.LogError("[Supabase] Cheia secreta nu are voie in aplicatie. Foloseste cheia publishable.");
            yield break;
        }

        string failedRun = null;
        foreach (string path in Directory.GetFiles(PendingFolder, "*.csv").OrderBy(p => p, StringComparer.Ordinal))
        {
            string[] parts = Path.GetFileNameWithoutExtension(path).Split(new[] { '_' }, 4);
            string run = parts[1], table = parts[3];
            if (run == failedRun || !File.Exists(path)) continue;

            using var request = new UnityWebRequest($"{config.projectUrl.TrimEnd('/')}/rest/v1/{table}", "POST")
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(File.ReadAllText(path))),
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = 15
            };
            request.SetRequestHeader("Content-Type", "text/csv");
            request.SetRequestHeader("Prefer", "return=minimal");
            request.SetRequestHeader("apikey", config.publishableKey);
            yield return request.SendWebRequest();

            string response = request.downloadHandler.text;
            bool alreadySent = request.responseCode == 409 && response.Contains("23505");
            if (request.result == UnityWebRequest.Result.Success || alreadySent)
            {
                File.Delete(path);
                Debug.Log($"[Supabase] Trimis: {table}, run {run}.");
                continue;
            }

            Debug.LogError($"[Supabase] {table}, run {run} netrimis ({request.responseCode} {request.error}): {response}. Reincerc la urmatoarea pornire.");
            if (request.result == UnityWebRequest.Result.ConnectionError) yield break;
            failedRun = run;
        }
    }
}
