using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace XIVChatHub;

/// <summary>One chat (a pad, a whisper, a channel or a feed) in its own window, with its own box.</summary>
public sealed class PopoutWindow : Window
{
    private readonly Plugin plugin;
    public ViewKey View { get; }
    private string input = "";
    private string? error;
    private int lastCount = -1;
    private bool stick = true;

    public PopoutWindow(Plugin plugin, ViewKey view, string id)
        : base($"{plugin.ChatWindow.TitleFor(view)} · XIVChatHub###XCHPop{id}")
    {
        this.plugin = plugin;
        View = view;
        Size = new Vector2(420, 360);
        SizeCondition = ImGuiCond.FirstUseEver;
        RespectCloseHotkey = false;
    }

    public override void OnClose() => plugin.ClosePopout(this);

    public override bool DrawConditions() => plugin.ChatReady;

    public override void Draw()
    {
        var cw = plugin.ChatWindow;
        var theme = plugin.Config.Theme;
        var lines = cw.MessagesFor(View);

        var inputH = ImGui.GetFrameHeightWithSpacing() + (error != null ? ImGui.GetTextLineHeightWithSpacing() : 0);
        if (ImGui.BeginChild("##poplines", new Vector2(0, -inputH), false))
        {
            string? lastSender = null;
            var lastTime = DateTime.MinValue;
            foreach (var e in lines)
            {
                var text = cw.CleanText(e.Text);
                if (string.IsNullOrEmpty(e.Sender))
                {
                    ImGui.PushTextWrapPos();
                    ImGui.TextColored(theme.MutedText, text);
                    ImGui.PopTextWrapPos();
                    lastSender = null;
                    continue;
                }
                if (e.Sender != lastSender || (e.Time - lastTime).TotalMinutes > 5)
                {
                    ImGui.Spacing();
                    ImGui.TextColored(cw.NameColorFor(e), e.Sender);
                    ImGui.SameLine();
                    ImGui.TextColored(theme.MutedText, cw.TimeText(e.Time));
                }
                ImGui.PushTextWrapPos();
                ImGui.TextColored(cw.TextColorFor(e), text + (e.Repeats > 0 ? $"  \u00D7{e.Repeats + 1}" : ""));
                ImGui.PopTextWrapPos();
                lastSender = e.Sender;
                lastTime = e.Time;
            }
            // Follow new lines unless you've scrolled up.
            if (lines.Count != lastCount && stick)
                ImGui.SetScrollHereY(1f);
            stick = ImGui.GetScrollY() >= ImGui.GetScrollMaxY() - 4f;
            lastCount = lines.Count;
        }
        ImGui.EndChild();

        if (error != null)
            ImGui.TextColored(theme.SpellError, error);
        ImGui.SetNextItemWidth(-1);
        var send = ImGui.InputTextWithHint("##popinput", $"Message {cw.TitleFor(View)}", ref input, 2000,
            ImGuiInputTextFlags.EnterReturnsTrue);
        if (send)
        {
            if (cw.SendFrom(View, input, out error))
                input = "";
            ImGui.SetKeyboardFocusHere(-1);
        }
    }
}
