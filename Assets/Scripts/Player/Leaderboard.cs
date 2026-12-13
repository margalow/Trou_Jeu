using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Local leaderboard of the longest survival times, persisted in PlayerPrefs.
/// </summary>
public static class Leaderboard
{
    const string PrefsKey = "Leaderboard";
    public const int MaxEntries = 10;

    [Serializable]
    public class Entry
    {
        public float time;  // seconds survived
    }

    [Serializable]
    class Data
    {
        public List<Entry> entries = new List<Entry>();
    }

    /// <summary>Entries sorted from the longest time to the shortest.</summary>
    public static List<Entry> Load()
    {
        string json = PlayerPrefs.GetString(PrefsKey, "");
        if (string.IsNullOrEmpty(json)) return new List<Entry>();
        try
        {
            Data data = JsonUtility.FromJson<Data>(json);
            return data?.entries ?? new List<Entry>();
        }
        catch (ArgumentException)
        {
            return new List<Entry>(); // corrupted save
        }
    }

    /// <summary>Adds a run and returns its rank (0 = best), or -1 if it did not make the top.</summary>
    public static int Submit(float time)
    {
        List<Entry> entries = Load();
        var newEntry = new Entry { time = time };
        entries.Add(newEntry);
        entries.Sort((a, b) => b.time.CompareTo(a.time));
        if (entries.Count > MaxEntries) entries.RemoveRange(MaxEntries, entries.Count - MaxEntries);

        PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(new Data { entries = entries }));
        PlayerPrefs.Save();
        return entries.IndexOf(newEntry);
    }

    public static void Clear()
    {
        PlayerPrefs.DeleteKey(PrefsKey);
    }

    public static string FormatTime(float seconds)
    {
        int total = Mathf.FloorToInt(seconds);
        return $"{total / 60}m{total % 60:00}s";
    }
}
