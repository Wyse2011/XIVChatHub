using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace XIVChatHub;

/// <summary>
/// XIVChatHub's own copy of your chat, saved to disk, so a plugin update, reload or crash doesn't
/// wipe the window. One file per character. Lines are stored as the game sent them (with links),
/// so restoring rebuilds everything: channels, whispers, pads, links and colours.
/// </summary>
public sealed class ChatArchive
{
    public sealed class Line
    {
        public long T { get; set; }           // unix ms
        public int K { get; set; }            // chat type
        public string S { get; set; } = "";   // sender, base64 of the game's bytes
        public string M { get; set; } = "";   // message, base64
        public bool Me { get; set; }
        public int Src { get; set; }
        public int Dst { get; set; }
    }

    private readonly List<Line> lines = new();
    private bool dirty;
    private long lastSaveTick = Environment.TickCount64;
    private string? file;

    public int Max { get; set; } = 6000;

    public long LastTime
    {
        get { lock (lines) return lines.Count == 0 ? 0 : lines[^1].T; }
    }

    private static string FileFor(string character) =>
        Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(),
            "chatlog-" + string.Concat(character.Where(c => char.IsLetterOrDigit(c) || c is '@' or '-' or '_')) + ".json");

    public void Add(Line line)
    {
        lock (lines)
        {
            lines.Add(line);
            if (lines.Count > Max)
                lines.RemoveRange(0, lines.Count - Max);
            dirty = true;
        }
    }

    /// <summary>Keeps lines in time order (after merging in older lines from the game's log).</summary>
    public void SortByTime()
    {
        lock (lines)
        {
            var sorted = lines.OrderBy(l => l.T).ToList();
            lines.Clear();
            lines.AddRange(sorted);
            if (lines.Count > Max)
                lines.RemoveRange(0, lines.Count - Max);
            dirty = true;
        }
    }

    public void Clear()
    {
        lock (lines)
        {
            lines.Clear();
            dirty = true;
        }
    }

    /// <summary>Loads this character's saved chat (and remembers which file to save to).</summary>
    public List<Line> Load(string character)
    {
        file = FileFor(character);
        lock (lines)
        {
            lines.Clear();
            try
            {
                if (File.Exists(file))
                    lines.AddRange(JsonConvert.DeserializeObject<List<Line>>(File.ReadAllText(file)) ?? []);
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Couldn't read the saved chat");
            }
            dirty = false;
            return lines.ToList();
        }
    }

    /// <summary>Saves now if anything changed (or if forced).</summary>
    public void Save(bool force = false)
    {
        if (file == null || (!dirty && !force))
            return;
        string json;
        lock (lines)
        {
            json = JsonConvert.SerializeObject(lines);
            dirty = false;
        }
        lastSaveTick = Environment.TickCount64;
        try
        {
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, file, true);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Couldn't save the chat");
        }
    }

    /// <summary>Every couple of minutes, in the background.</summary>
    public void SaveOccasionally()
    {
        if (dirty && Environment.TickCount64 - lastSaveTick > 120_000)
        {
            lastSaveTick = Environment.TickCount64;
            System.Threading.Tasks.Task.Run(() => Save());
        }
    }

    /// <summary>Forget the file (logging out) after a final save.</summary>
    public void Close()
    {
        Save();
        file = null;
        lock (lines) lines.Clear();
    }

    public bool IsOpen => file != null;
}
