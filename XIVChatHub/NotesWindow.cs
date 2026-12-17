using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;

namespace XIVChatHub;

/// <summary>
/// The Notebook: your own notes, filed under headings (a partner's name, "Triggers"…). In Use
/// mode every line is clickable: it goes into the message box, and lines that are commands get a
/// ▶ button that sends them straight away.
/// </summary>
public sealed class NotesWindow : Window
{
    private readonly Plugin plugin;
    private string search = "";
    private string? selectedId;
    private bool editing;
    private string? deleteArmedId;
    private long deleteArmedTick;
    private bool dirty;

    public NotesWindow(Plugin plugin) : base("XIVChatHub · Notebook###XIVChatHubNotes")
    {
        this.plugin = plugin;
        Size = new Vector2(640, 520);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(420, 260), MaximumSize = new Vector2(2400, 2400) };
    }

    private Configuration Config => plugin.Config;
    private Theme T => Config.Theme;
    private List<Note> Notes => Config.Notes;

    public override void OnClose()
    {
        SaveIfDirty();
    }

    private void SaveIfDirty()
    {
        if (!dirty) return;
        dirty = false;
        Config.Save();
    }

    public override void Draw()
    {
        var selected = Notes.FirstOrDefault(n => n.Id == selectedId);
        if (selected == null && Notes.Count > 0)
        {
            selected = Ordered().FirstOrDefault();
            selectedId = selected?.Id;
        }

        var leftW = MathF.Min(230f, ImGui.GetContentRegionAvail().X * 0.38f);
        if (ImGui.BeginChild("##noteslist", new Vector2(leftW, 0), true))
            DrawList();
        ImGui.EndChild();

        ImGui.SameLine();

        if (ImGui.BeginChild("##notepage", Vector2.Zero, false))
        {
            if (selected == null)
                DrawEmpty();
            else
                DrawPage(selected);
        }
        ImGui.EndChild();
    }

    // ------------------------------------------------------------------ list

    private IEnumerable<Note> Ordered() =>
        Notes.OrderByDescending(n => n.Pinned)
             .ThenBy(n => n.Group.Length == 0 ? 1 : 0)
             .ThenBy(n => n.Group, StringComparer.OrdinalIgnoreCase)
             .ThenBy(n => n.Title, StringComparer.OrdinalIgnoreCase);

    private void DrawList()
    {
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##notesearch", "Search notes…", ref search, 100);

        if (ImGui.Button("+ New note", new Vector2(-1, 0)))
        {
            var group = Notes.FirstOrDefault(n => n.Id == selectedId)?.Group ?? "";
            var note = new Note { Title = "New note", Group = group };
            Notes.Add(note);
            selectedId = note.Id;
            editing = true;
            Config.Save();
        }
        ImGui.Separator();

        var q = search.Trim();
        var list = Ordered().Where(n => q.Length == 0 ||
                                        n.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                        n.Group.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                        n.Text.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        // Pinned first, then by heading.
        string? lastHeading = null;
        foreach (var n in list)
        {
            var heading = n.Pinned ? "Pinned" : n.Group.Length == 0 ? "Other" : n.Group;
            if (heading != lastHeading)
            {
                if (lastHeading != null) ImGui.Spacing();
                ImGui.TextColored(T.MutedText, heading.ToUpperInvariant());
                lastHeading = heading;
            }

            var label = (n.Title.Length == 0 ? "(untitled)" : n.Title) + "##note" + n.Id;
            if (ImGui.Selectable(label, n.Id == selectedId))
            {
                SaveIfDirty();
                selectedId = n.Id;
                editing = false;
            }
            if (ImGui.BeginPopupContextItem("##notectx" + n.Id))
            {
                if (ImGui.MenuItem(n.Pinned ? "Unpin" : "Pin to top"))
                {
                    n.Pinned = !n.Pinned;
                    Config.Save();
                }
                if (ImGui.MenuItem("Duplicate"))
                {
                    var copy = new Note { Title = n.Title + " (copy)", Group = n.Group, Text = n.Text };
                    Notes.Add(copy);
                    selectedId = copy.Id;
                    Config.Save();
                }
                ImGui.Separator();
                if (ImGui.MenuItem("Delete"))
                {
                    Notes.Remove(n);
                    if (selectedId == n.Id) selectedId = null;
                    Config.Save();
                }
                ImGui.EndPopup();
            }
        }

        if (list.Count == 0 && Notes.Count > 0)
            ImGui.TextColored(T.MutedText, "No notes match.");
    }

    // ------------------------------------------------------------------ page

    private void DrawEmpty()
    {
        ImGui.TextWrapped("Your Notebook is empty.");
        ImGui.Spacing();
        ImGui.TextColored(T.MutedText, "Keep anything you want to come back to: triggers, partner notes,\n" +
                                       "commands you use a lot. File notes under a heading (like a\n" +
                                       "partner's name) to keep them together.");
        ImGui.Spacing();
        ImGui.TextColored(T.MutedText, "In a note, click any line to put it in your message box.\n" +
                                       "Lines that start with \"/\" get a play button to send them right away.");
        ImGui.Spacing();
        if (ImGui.Button("Create an example note"))
        {
            var note = new Note
            {
                Title = "Example",
                Group = "Triggers",
                Text = "# Greetings\n/em waves at <t> warmly.\n/hug <t>\n\n# Notes\nLikes tea, hates mornings.\nAsk about the garden next time.",
            };
            Notes.Add(note);
            selectedId = note.Id;
            Config.Save();
        }
    }

    private void DrawPage(Note note)
    {
        // Title and heading.
        var title = note.Title;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##notetitle", "Title", ref title, 120))
        {
            note.Title = title;
            dirty = true;
        }
        if (ImGui.IsItemDeactivatedAfterEdit()) SaveIfDirty();

        var group = note.Group;
        ImGui.SetNextItemWidth(MathF.Max(120f, ImGui.GetContentRegionAvail().X - 190f));
        if (ImGui.InputTextWithHint("##notegroup", "Heading (e.g. a partner's name)", ref group, 80))
        {
            note.Group = group;
            dirty = true;
        }
        if (ImGui.IsItemDeactivatedAfterEdit()) SaveIfDirty();

        // Existing headings, to file it quickly.
        ImGui.SameLine();
        var groups = Notes.Select(n => n.Group).Where(g => g.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
                          .OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ToList();
        ImGui.BeginDisabled(groups.Count == 0);
        if (ImGui.Button("Headings…"))
            ImGui.OpenPopup("##notegroups");
        ImGui.EndDisabled();
        if (ImGui.BeginPopup("##notegroups"))
        {
            foreach (var g in groups)
                if (ImGui.Selectable(g, string.Equals(g, note.Group, StringComparison.OrdinalIgnoreCase)))
                {
                    note.Group = g;
                    Config.Save();
                }
            ImGui.EndPopup();
        }

        // Use / Edit toggle.
        ImGui.SameLine();
        if (ImGui.Button(editing ? "Done" : "Edit", new Vector2(60, 0)))
        {
            editing = !editing;
            SaveIfDirty();
        }

        ImGui.Separator();

        if (editing)
            DrawEditor(note);
        else
            DrawUse(note);
    }

    private void DrawEditor(Note note)
    {
        ImGui.TextColored(T.MutedText, "One thing per line. \"# Heading\" makes a heading; lines starting with \"/\" get a play button to send them.");
        ImGui.TextColored(T.MutedText, "Blanks: {target} {targetfirst} {me} {mefirst} are filled in when you use a line.");
        ImGui.TextColored(T.MutedText, "Pin a note and its lines become Ctrl+1…9 while you type (first nine, in order).");
        var text = note.Text;
        var size = ImGui.GetContentRegionAvail() - new Vector2(0, ImGui.GetFrameHeightWithSpacing());
        if (ImGui.InputTextMultiline("##notetext", ref text, 20000, size))
        {
            note.Text = text;
            dirty = true;
        }
        if (ImGui.IsItemDeactivatedAfterEdit()) SaveIfDirty();

        // Delete (click twice).
        var armed = deleteArmedId == note.Id && Environment.TickCount64 - deleteArmedTick < 3000;
        if (ImGui.Button(armed ? "Click again to delete" : "Delete note"))
        {
            if (armed)
            {
                Notes.Remove(note);
                selectedId = null;
                deleteArmedId = null;
                editing = false;
                Config.Save();
            }
            else
            {
                deleteArmedId = note.Id;
                deleteArmedTick = Environment.TickCount64;
            }
        }
    }

    private void DrawUse(Note note)
    {
        if (note.Text.Trim().Length == 0)
        {
            ImGui.TextColored(T.MutedText, "This note is empty. Click Edit to write in it.");
            return;
        }

        if (!ImGui.BeginChild("##noteuse", Vector2.Zero, false))
        {
            ImGui.EndChild();
            return;
        }

        var lines = note.Text.Replace("\r", "").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd();
            if (line.Trim().Length == 0)
            {
                ImGui.Spacing();
                continue;
            }

            if (line.StartsWith('#'))
            {
                ImGui.Spacing();
                ImGui.TextColored(T.ActionButton, line.TrimStart('#').Trim());
                continue;
            }

            ImGui.PushID(i);
            var text = line.Trim();
            var isCommand = text.StartsWith('/');

            // ▶ sends a command right away.
            if (isCommand)
            {
                bool send;
                using (Plugin.PluginInterface.UiBuilder.IconFontHandle.Push())
                    send = ImGui.Button(FontAwesomeIcon.Play.ToIconString() + "##send");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Send this now");
                if (send)
                    SendNow(Fill(text));
                ImGui.SameLine();
            }
            else
            {
                ImGui.Dummy(new Vector2(ImGui.GetFrameHeight(), 0));
                ImGui.SameLine();
            }

            // The line itself: click to put it in the message box.
            var start = ImGui.GetCursorScreenPos();
            var width = ImGui.GetContentRegionAvail().X;
            var textSize = ImGui.CalcTextSize(text, false, width);
            var h = MathF.Max(textSize.Y, ImGui.GetFrameHeight());
            var clicked = ImGui.InvisibleButton("##line", new Vector2(width, h));
            var hovered = ImGui.IsItemHovered();
            var dl = ImGui.GetWindowDrawList();
            if (hovered)
                dl.AddRectFilled(start, start + new Vector2(width, h), ImGui.GetColorU32(T.ButtonIdle with { W = 0.5f }), 4f);
            var col = isCommand ? T.ActionButton : T.HeaderText;
            ImGui.SetCursorScreenPos(start + new Vector2(4, (h - textSize.Y) / 2f));
            ImGui.PushTextWrapPos(start.X + width - 4);
            ImGui.TextColored(col, text);
            ImGui.PopTextWrapPos();
            ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, start.Y + h + ImGui.GetStyle().ItemSpacing.Y));
            ImGui.Dummy(Vector2.Zero);

            if (hovered)
                ImGui.SetTooltip("Click to put this in your message box" + (isCommand ? " · the play button sends it now" : ""));
            if (clicked)
                plugin.ChatWindow.SetInputText(Fill(text));
            ImGui.PopID();
        }
        ImGui.EndChild();
    }

    /// <summary>
    /// Blanks in a note: {target} (who you're targeting), {targetfirst} (their first name),
    /// {me} and {mefirst} (you).
    /// </summary>
    public static string Fill(string text)
    {
        if (text.IndexOf('{') < 0) return text;
        var target = Plugin.TargetManager.Target?.Name.TextValue ?? "";
        var me = Plugin.PlayerState.CharacterName ?? "";
        static string First(string s) => s.Split(' ')[0];
        return text.Replace("{target}", target, StringComparison.OrdinalIgnoreCase)
                   .Replace("{targetfirst}", First(target), StringComparison.OrdinalIgnoreCase)
                   .Replace("{me}", me, StringComparison.OrdinalIgnoreCase)
                   .Replace("{mefirst}", First(me), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Ctrl+1…9 while typing: the lines of your pinned notes, top to bottom (first nine).</summary>
    public List<string> QuickLines() =>
        Notes.Where(n => n.Pinned)
             .OrderBy(n => n.Title, StringComparer.OrdinalIgnoreCase)
             .SelectMany(n => n.Text.Replace("\r", "").Split('\n'))
             .Select(l => l.Trim())
             .Where(l => l.Length > 0 && !l.StartsWith('#'))
             .Take(9)
             .ToList();

    private void SendNow(string text)
    {
        if (ChatSender.Validate(text) is { } err)
        {
            Plugin.ChatGui.PrintError($"[XIVChatHub] {err}");
            return;
        }
        plugin.Send(text);
    }
}
