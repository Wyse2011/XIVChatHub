using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace XIVChatHub;

/// <summary>
/// A pad (from Inkwell / Snooper): a named view that follows a set of people and shows
/// everything they say in any channel, plus (optionally) your own lines and tells to them.
/// </summary>
[Serializable]
public class PadConfig
{
    public int Id { get; set; }
    public string Name { get; set; } = "Pad";
    public Vector4 Color { get; set; } = new(0.55f, 0.75f, 1f, 1f);

    /// <summary>"First Last" or "First Last@World".</summary>
    public List<string> People { get; set; } = new();

    /// <summary>Also follow whoever you currently have targeted (like Snooper).</summary>
    public bool FollowTarget { get; set; }

    /// <summary>Show your own lines (in the channels they're talking in) and tells you send them.</summary>
    public bool IncludeMyLines { get; set; } = true;

    /// <summary>Where the pad's message box sends: a chat prefix like "/s " or "/p ", or "tell:Name@World".</summary>
    public string SendTo { get; set; } = "/s ";

    // Alerts
    public bool Blink { get; set; } = true;
    public bool Sound { get; set; }
    public int SoundEffect { get; set; } = 3;
    /// <summary>Only alert when you're not already looking at this pad.</summary>
    public bool AlertOnlyWhenAway { get; set; } = true;

    /// <summary>What you were writing in this pad (kept between sessions).</summary>
    public string Draft { get; set; } = "";
}

/// <summary>Live (not saved) state for a pad: unread count and when it last flashed.</summary>
public sealed class PadState
{
    public int Unread;
    public long AlertTick;
}

/// <summary>Keeps track of pads, who's in them, and alerts when someone in a pad posts.</summary>
public sealed class PadManager
{
    private readonly Plugin plugin;
    private readonly Dictionary<int, PadState> states = new();

    public PadManager(Plugin plugin) => this.plugin = plugin;

    private Configuration Config => plugin.Config;

    public List<PadConfig> Pads => Config.Pads;

    public PadConfig? Get(int id) => Config.Pads.FirstOrDefault(p => p.Id == id);

    public PadState State(int id)
    {
        lock (states)
        {
            if (!states.TryGetValue(id, out var s))
                states[id] = s = new PadState();
            return s;
        }
    }

    public PadConfig Create(string? name = null, IEnumerable<string>? people = null)
    {
        var id = Config.Pads.Count == 0 ? 1 : Config.Pads.Max(p => p.Id) + 1;
        var pad = new PadConfig
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(name) ? $"Pad {id}" : name.Trim(),
            Color = ChatWindow.PleasantColor($"pad{id}{name}"),
        };
        if (people != null)
            pad.People.AddRange(people);
        Config.Pads.Add(pad);
        Config.Save();
        return pad;
    }

    public void Delete(int id)
    {
        Config.Pads.RemoveAll(p => p.Id == id);
        Config.Save();
        lock (states) states.Remove(id);
        if (plugin.Store.Selected.Pad == id)
            plugin.Store.Select(ViewKey.Of(ChannelId.General));
    }

    public void Move(int id, int newIndex)
    {
        var pad = Get(id);
        if (pad == null) return;
        Config.Pads.Remove(pad);
        Config.Pads.Insert(Math.Clamp(newIndex, 0, Config.Pads.Count), pad);
        Config.Save();
    }

    public void AddPerson(PadConfig pad, string person)
    {
        person = person.Trim();
        if (person.Length == 0 || pad.People.Any(p => SamePerson(p, person)))
            return;
        pad.People.Add(person);
        Config.Save();
    }

    public void RemovePerson(PadConfig pad, string person)
    {
        pad.People.RemoveAll(p => string.Equals(p, person, StringComparison.OrdinalIgnoreCase));
        Config.Save();
    }

    public void MarkRead(int id) => State(id).Unread = 0;

    /// <summary>You, as a pad member: "First Last@HomeWorld" (null when not logged in).</summary>
    public static string? Me()
    {
        var name = Plugin.PlayerState.CharacterName;
        if (string.IsNullOrEmpty(name))
            return null;
        var world = Plugin.PlayerState.HomeWorld.ValueNullable?.Name.ExtractText();
        return string.IsNullOrEmpty(world) ? name : $"{name}@{world}";
    }

    // ------------------------------------------------------------------ targets

    /// <summary>Your current target, if it's a player: ("First Last", "World").</summary>
    public static (string Name, string World)? CurrentTargetPlayer()
    {
        try
        {
            if (Plugin.TargetManager.Target is IPlayerCharacter pc && pc.ObjectKind == ObjectKind.Pc)
                return (pc.Name.TextValue, pc.HomeWorld.ValueNullable?.Name.ExtractText() ?? "");
        }
        catch
        {
            // Target vanished mid-read.
        }
        return null;
    }

    // Updated on the game thread every frame (target can't be read safely from elsewhere).
    private (string Name, string World)? followedTarget;
    public (string Name, string World)? FollowedTarget => followedTarget;

    public void Update() => followedTarget = CurrentTargetPlayer();

    // ------------------------------------------------------------------ matching

    /// <summary>Is this line something the pad should show?</summary>
    public bool Shows(PadConfig pad, ChatEntry e)
    {
        if (Channels.IsTell(e.Type) && e.Outgoing)
            return pad.IncludeMyLines && IsMember(pad, e.Target, e.TargetWorld);
        if (e.FromSelf)
            // You're shown if "My lines" is on, or if you've added yourself (+ Me).
            return (pad.IncludeMyLines && (pad.People.Count > 0 || pad.FollowTarget)) ||
                   IsMember(pad, e.Sender, e.SenderWorld);
        return IsMember(pad, e.Sender, e.SenderWorld);
    }

    public bool IsMember(PadConfig pad, string name, string world)
    {
        if (string.IsNullOrEmpty(name))
            return false;
        foreach (var p in pad.People)
            if (Matches(p, name, world))
                return true;
        return pad.FollowTarget && followedTarget is { } t &&
               string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase) &&
               (string.IsNullOrEmpty(world) || string.IsNullOrEmpty(t.World) || string.Equals(t.World, world, StringComparison.OrdinalIgnoreCase));
    }

    private static bool Matches(string person, string name, string world)
    {
        var at = person.IndexOf('@');
        var pName = at >= 0 ? person[..at] : person;
        var pWorld = at >= 0 ? person[(at + 1)..] : "";
        if (!string.Equals(pName.Trim(), name, StringComparison.OrdinalIgnoreCase))
            return false;
        return pWorld.Length == 0 || string.IsNullOrEmpty(world) || string.Equals(pWorld.Trim(), world, StringComparison.OrdinalIgnoreCase);
    }

    private static bool SamePerson(string a, string b) =>
        string.Equals(a.Split('@')[0].Trim(), b.Split('@')[0].Trim(), StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ alerts

    /// <summary>Called for every new chat line (game thread). Flags pads whose people just spoke.</summary>
    public void OnNewLine(ChatEntry e, bool fromHistory)
    {
        if (fromHistory || e.FromSelf || e.Outgoing)
            return;

        foreach (var pad in Config.Pads)
        {
            if (!IsMember(pad, e.Sender, e.SenderWorld))
                continue;

            var viewing = plugin.ChatWindow.IsOpen && plugin.Store.Selected.Pad == pad.Id;
            if (viewing && pad.AlertOnlyWhenAway)
                continue;

            var state = State(pad.Id);
            if (!viewing)
                state.Unread++;
            if (pad.Blink)
                state.AlertTick = Environment.TickCount64;
            if (pad.Sound)
                AlertSound.PlayGame(pad.SoundEffect);
        }
    }
}
