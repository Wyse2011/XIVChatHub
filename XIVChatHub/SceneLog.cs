using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Text;

namespace XIVChatHub;

/// <summary>
/// Saves a chat (a pad, a whisper, a channel…) as a log you can keep or share: a plain text file
/// and a web page with the same colours and names as in the window.
/// </summary>
public static class SceneLog
{
    public static string Folder => Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "Logs");

    /// <summary>Writes the log, opens the folder, and returns the web page's path.</summary>
    public static string? Save(string title, IReadOnlyList<ChatEntry> lines, Configuration config, Func<ChatEntry, Vector4> nameColor,
                               Func<ChatEntry, Vector4> textColor)
    {
        if (lines.Count == 0)
            return null;
        Directory.CreateDirectory(Folder);
        var stamp = DateTime.Now.ToString("yyyy-MM-dd HHmm");
        var safe = string.Concat(title.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')).Trim();
        if (safe.Length == 0) safe = "chat";
        var basePath = Path.Combine(Folder, $"{safe} {stamp}");

        // Plain text.
        var txt = new StringBuilder();
        txt.AppendLine(title);
        txt.AppendLine($"{lines[0].Time:dddd d MMMM yyyy, HH:mm} – {lines[^1].Time:HH:mm}");
        txt.AppendLine();
        foreach (var e in lines)
        {
            var who = string.IsNullOrEmpty(e.Sender) ? "" : e.Sender + ": ";
            txt.AppendLine($"[{e.Time:HH:mm}] {who}{Clean(e.Text)}");
        }
        File.WriteAllText(basePath + ".txt", txt.ToString());

        // Web page.
        var t = config.Theme;
        static string Css(Vector4 c) =>
            $"rgba({(int)(c.X * 255)},{(int)(c.Y * 255)},{(int)(c.Z * 255)},{Math.Clamp(c.W, 0.2f, 1f):0.##})";
        var html = new StringBuilder();
        html.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>").Append(WebUtility.HtmlEncode(title)).Append("</title><style>");
        html.Append("body{margin:0;background:#16171a;color:#dcddde;font:15px/1.5 'Segoe UI',system-ui,sans-serif}");
        html.Append("main{max-width:860px;margin:0 auto;padding:32px 24px}h1{font-size:22px;margin:0 0 4px}");
        html.Append(".when{color:#8e9297;margin-bottom:24px}.m{margin:2px 0 10px}.h{font-weight:600}.t{color:#72767d;font-size:12px;margin-left:8px}");
        html.Append(".x{white-space:pre-wrap}.sys{color:#8e9297;font-style:italic;margin:4px 0}</style></head><body><main>");
        html.Append("<h1>").Append(WebUtility.HtmlEncode(title)).Append("</h1>");
        html.Append("<div class=\"when\">").Append(WebUtility.HtmlEncode($"{lines[0].Time:dddd d MMMM yyyy, HH:mm} – {lines[^1].Time:HH:mm}")).Append("</div>");
        string? lastSender = null;
        var lastTime = DateTime.MinValue;
        foreach (var e in lines)
        {
            var text = WebUtility.HtmlEncode(Clean(e.Text));
            if (string.IsNullOrEmpty(e.Sender))
            {
                html.Append("<div class=\"sys\">").Append(text).Append("</div>");
                lastSender = null;
                continue;
            }
            var newGroup = e.Sender != lastSender || (e.Time - lastTime).TotalMinutes > 5;
            if (newGroup)
                html.Append("<div class=\"h\" style=\"color:").Append(Css(nameColor(e))).Append("\">")
                    .Append(WebUtility.HtmlEncode(e.Sender)).Append("<span class=\"t\">").Append($"{e.Time:HH:mm}").Append("</span></div>");
            html.Append("<div class=\"m x\" style=\"color:").Append(Css(textColor(e))).Append("\">").Append(text).Append("</div>");
            lastSender = e.Sender;
            lastTime = e.Time;
        }
        html.Append("</main></body></html>");
        File.WriteAllText(basePath + ".html", html.ToString());

        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{basePath}.html\"") { UseShellExecute = true }); }
        catch (Exception ex) { Plugin.Log.Debug(ex, "Couldn't open the logs folder"); }
        return basePath + ".html";
    }

    /// <summary>Drops the game's private icon characters and the spaces kept for icons.</summary>
    private static string Clean(string s) =>
        new string(s.Where(c => c < '\uE000' || c > '\uF8FF').ToArray()).Replace(Plugin.IconSpace, " ");
}
