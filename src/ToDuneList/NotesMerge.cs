using System;

namespace ToDuneList;

/// <summary>
/// Combines two people's edits to the shared notes. Given the text both started from (base),
/// your text (local) and the text that just arrived (remote), keeps both changes when they
/// touch different parts. When they touch the same part, yours stays and theirs is added
/// on a new line below, so nothing anyone typed is lost.
/// </summary>
public static class NotesMerge
{
    /// <param name="caret">Your caret position in <paramref name="local"/>; moved so it stays next to the same text.</param>
    public static string Merge(string @base, string local, string remote, ref int caret)
    {
        if (remote == @base || remote == local) return local;
        var (rs, re, rt) = Change(@base, remote);
        if (local == @base) { caret = MapCaret(caret, rs, re, rt.Length); return remote; }
        var (ls, le, lt) = Change(@base, local);

        int localShift = lt.Length - (le - ls);
        if (le <= rs && !(ls == le && rs == re && ls == rs))
        {
            // Your change is before theirs.
            caret = MapCaret(caret, rs + localShift, re + localShift, rt.Length);
            return @base[..ls] + lt + @base[le..rs] + rt + @base[re..];
        }
        if (re <= ls)
        {
            // Their change is before yours (or both are insertions at the same spot: theirs goes first).
            caret = MapCaret(caret, rs, re, rt.Length);
            return @base[..rs] + rt + @base[re..ls] + lt + @base[le..];
        }

        // Same part edited by both: keep yours, add what they wrote below.
        var theirs = rt.Trim();
        if (theirs.Length == 0 || local.Contains(theirs, StringComparison.Ordinal)) return local;
        return local + (local.Length == 0 || local.EndsWith('\n') ? "" : "\r\n") + theirs;
    }

    /// <summary>The one span of <paramref name="a"/> that differs from <paramref name="b"/>: [start, end) in a, replaced by text.</summary>
    private static (int start, int end, string text) Change(string a, string b)
    {
        int max = Math.Min(a.Length, b.Length);
        int p = 0;
        while (p < max && a[p] == b[p]) p++;
        int s = 0;
        while (s < max - p && a[a.Length - 1 - s] == b[b.Length - 1 - s]) s++;
        // Don't split a CRLF pair.
        if (p > 0 && p < a.Length && a[p - 1] == '\r' && a[p] == '\n') p--;
        return (p, a.Length - s, b.Substring(p, b.Length - s - p));
    }

    /// <summary>Moves a caret through the replacement of [start, end) by newLength characters.</summary>
    private static int MapCaret(int caret, int start, int end, int newLength)
    {
        if (caret <= start) return caret;
        if (caret >= end) return caret + newLength - (end - start);
        return start + newLength;
    }
}
