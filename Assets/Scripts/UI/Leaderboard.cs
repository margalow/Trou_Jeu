using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Local leaderboard (best scores first), saved in PlayerPrefs.</summary>
public static class Leaderboard
{
    [Serializable]
    public class Entry
    {
        public string name;
        public int score;
    }

    [Serializable]
    private class Data
    {
        public List<Entry> entries = new List<Entry>();
    }

    public const int MaxEntries = 10;
    private const string PrefsKey = "leaderboard";

    public static bool HasEntries => Load().Count > 0;

    public static List<Entry> Load()
    {
        string json = PlayerPrefs.GetString(PrefsKey, "");
        if (string.IsNullOrEmpty(json))
            return new List<Entry>();

        Data data = JsonUtility.FromJson<Data>(json);
        return data?.entries ?? new List<Entry>();
    }

    public static void Add(string name, int score)
    {
        List<Entry> entries = Load();
        entries.Add(new Entry { name = string.IsNullOrWhiteSpace(name) ? "Anonyme" : name.Trim(), score = score });
        entries.Sort((a, b) => b.score.CompareTo(a.score)); // List.Sort isn't stable, which is fine for ties
        if (entries.Count > MaxEntries)
            entries.RemoveRange(MaxEntries, entries.Count - MaxEntries);

        PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(new Data { entries = entries }));
        PlayerPrefs.Save();
    }
}
