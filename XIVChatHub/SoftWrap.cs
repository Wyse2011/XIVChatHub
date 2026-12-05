using System.Text;
using System.Text.RegularExpressions;

namespace XIVChatHub;

/// <summary>
/// Word wrap for the message box. ImGui's text box can't wrap, so we insert "soft" breaks
/// (\r\n, which ImGui draws as a plain line break) that are stripped before anything is sent.
/// Real paragraph breaks are a lone \n. Also repairs the box after Backspace/Delete land on a
/// soft break, so editing across a wrapped line behaves normally.
/// No ImGui dependency (text is measured through a delegate), so it can be tested on its own.
/// </summary>
public static partial class SoftWrap
{
    public const string Break = "\r\n";

    /// <summary>The text without soft breaks.</summary>
    public static string Logical(string s) => s.Replace(Break, "").Replace("\r", "");

    public static int HardBreaks(string logical) => logical.Count(c => c == '\n');

    /// <summary>Inserts soft breaks so no line is wider than <paramref name="width"/>.</summary>
    public static string Wrap(string logical, Func<string, float> measure, float width)
    {
        var sb = new StringBuilder(logical.Length + 16);
        var lines = logical.Split('\n');
        for (var li = 0; li < lines.Length; li++)
        {
            if (li > 0) sb.Append('\n');
            float x = 0;
            foreach (Match m in TokenRegex().Matches(lines[li]))
            {
                var token = m.Value;
                var visible = measure(token.TrimEnd());
                if (x > 0 && x + visible > width)
                {
                    sb.Append(Break);
                    x = 0;
                }
                if (visible > width)
                {
                    // One very long word: break it wherever it runs out of room.
                    for (var i = 0; i < token.Length; i++)
                    {
                        var len = char.IsHighSurrogate(token[i]) && i + 1 < token.Length ? 2 : 1;
                        var piece = token.Substring(i, len);
                        var w = measure(piece);
                        if (x > 0 && x + w > width)
                        {
                            sb.Append(Break);
                            x = 0;
                        }
                        sb.Append(piece);
                        x += w;
                        i += len - 1;
                    }
                    continue;
                }
                sb.Append(token);
                x += measure(token);
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Turns the box's raw text (after an edit) back into logical text and cursor, fixing up edits
    /// that hit a soft break:
    /// <list type="bullet">
    /// <item>Backspace at the start of a wrapped line deletes the hidden \n, leaving a lone \r:
    /// we delete the character before it instead (what Backspace should do).</item>
    /// <item>Delete at the end of a wrapped line deletes the hidden \r, leaving a lone \n that
    /// would look like a paragraph break: we drop it and delete the next character instead.</item>
    /// </list>
    /// </summary>
    /// <param name="cursor">Cursor position in <paramref name="raw"/> (characters).</param>
    /// <param name="previousHardBreaks">Paragraph breaks before this edit (to tell Delete from Ctrl+Enter).</param>
    public static (string Logical, int Cursor) Repair(string raw, int cursor, int previousHardBreaks)
    {
        var sb = new StringBuilder(raw.Length);
        var logicalCursor = -1;
        var orphanNewlineAt = -1;

        for (var i = 0; i < raw.Length; i++)
        {
            if (i == cursor) logicalCursor = sb.Length;
            var c = raw[i];

            if (c == '\r' && i + 1 < raw.Length && raw[i + 1] == '\n')
            {
                // Intact soft break: skip both.
                if (i + 1 == cursor) logicalCursor = sb.Length;
                i++;
                continue;
            }

            if (c == '\r')
            {
                // Lone \r: Backspace removed the \n of a soft break. Delete the character before it instead.
                if (sb.Length > 0)
                {
                    sb.Length--;
                    if (logicalCursor > sb.Length) logicalCursor = sb.Length;
                }
                continue;
            }

            if (c == '\n' && i == cursor && (i == 0 || raw[i - 1] != '\r'))
                orphanNewlineAt = sb.Length; // a \n right after the cursor: maybe Delete ate the \r

            sb.Append(c);
        }
        if (logicalCursor < 0) logicalCursor = sb.Length;

        var logical = sb.ToString();
        if (orphanNewlineAt >= 0 && HardBreaks(logical) > previousHardBreaks)
        {
            // Delete at the end of a wrapped line: remove the stray \n and the next character.
            logical = logical.Remove(orphanNewlineAt, 1);
            if (orphanNewlineAt < logical.Length)
                logical = logical.Remove(orphanNewlineAt, 1);
        }

        return (logical, Math.Min(logicalCursor, logical.Length));
    }

    /// <summary>Where a logical cursor position lands in wrapped text (characters).</summary>
    public static int MapCursor(string wrapped, int logicalCursor)
    {
        int li = 0, wi = 0;
        while (li < logicalCursor && wi < wrapped.Length)
        {
            if (wrapped[wi] == '\r' && wi + 1 < wrapped.Length && wrapped[wi + 1] == '\n')
            {
                wi += 2;
                continue;
            }
            wi++;
            li++;
        }
        // Don't leave the cursor in front of a soft break at the start of a line's worth of text:
        // if it sits exactly on a soft break, put it after (start of the next line).
        if (wi + 1 < wrapped.Length && wrapped[wi] == '\r' && wrapped[wi + 1] == '\n' && li == logicalCursor && li > 0)
            wi += 2;
        return wi;
    }

    /// <summary>
    /// Keeps the cursor off the middle of a soft break (between \r and \n), moving it in the
    /// direction you were going.
    /// </summary>
    public static int NormalizeCursor(string raw, int cursor, int previousCursor)
    {
        if (cursor > 0 && cursor < raw.Length && raw[cursor - 1] == '\r' && raw[cursor] == '\n')
            return cursor > previousCursor ? cursor + 1 : cursor - 1;
        return cursor;
    }

    [GeneratedRegex(@"\S+\s*|\s+")]
    private static partial Regex TokenRegex();
}
