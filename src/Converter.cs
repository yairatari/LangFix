using System.Collections.Generic;
using System.Text;

// Pure logic: no Windows calls, no state beyond the two tables.
public class Converter
{
    readonly Dictionary<char, char> toHe = new Dictionary<char, char>();
    readonly Dictionary<char, char> toEn = new Dictionary<char, char>();

    // Each string lists the characters of the same physical keys, in the same order ('\0' = none).
    public Converter(string enBase, string heBase, string enShift, string heShift)
    {
        Fill(enBase, heBase);
        Fill(enShift, heShift);
        // Capitals come from Shift, Caps Lock or auto-capitalisation; what was meant is the letter key.
        for (char c = 'A'; c <= 'Z'; c++)
        {
            char he;
            if (toHe.TryGetValue(char.ToLowerInvariant(c), out he)) toHe[c] = he;
            toEn.Remove(c);
        }
    }

    void Fill(string en, string he)
    {
        for (int i = 0; i < en.Length; i++)
        {
            if (en[i] == '\0' || he[i] == '\0') continue;
            if (!toHe.ContainsKey(en[i])) toHe[en[i]] = he[i];
            if (!toEn.ContainsKey(he[i])) toEn[he[i]] = en[i];
        }
    }

    public static bool IsHebrew(char c) { return c >= 'א' && c <= 'ת'; }
    static bool IsLatin(char c) { return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'); }

    // The majority of letters decides the direction; with no letters, the active layout does.
    public static bool GoesToHebrew(string text, bool hebrewLayoutActive)
    {
        int he = 0, en = 0;
        foreach (char c in text) { if (IsHebrew(c)) he++; else if (IsLatin(c)) en++; }
        return he == en ? !hebrewLayoutActive : en > he;
    }

    public static string LastWord(string text)
    {
        string t = text.TrimEnd();
        return t.Substring(t.LastIndexOfAny(new[] { ' ', '\t', '\r', '\n' }) + 1);
    }

    static bool HasLetters(string s) { foreach (char c in s) if (IsHebrew(c) || IsLatin(c)) return true; return false; }

    // Word by word, so that words already in the target language keep their punctuation ("שלום, akuo").
    public string ConvertWords(string text, bool toHebrew)
    {
        if (!HasLetters(text)) return Convert(text, toHebrew);
        return System.Text.RegularExpressions.Regex.Replace(text, @"\S+", m =>
            HasLetters(m.Value) && GoesToHebrew(m.Value, !toHebrew) == toHebrew ? Convert(m.Value, toHebrew) : m.Value);
    }

    public string Convert(string text, bool toHebrew)
    {
        var map = toHebrew ? toHe : toEn;
        var sb = new StringBuilder(text.Length);
        foreach (char c in text) { char r; sb.Append(map.TryGetValue(c, out r) ? r : c); }
        return sb.ToString();
    }
}

// The word being typed right now, and nothing else.
public class WordBuffer
{
    string text = "", original;
    public string Text { get { return text; } }
    // What stood here before the last conversion, if nothing was typed since.
    public string Original { get { return original; } }

    public void Type(char c)
    {
        KeepLastWord();
        if (c == ' ') { if (text.Length > 0) text += c; return; }
        if (text.EndsWith(" ") || text.Length >= 100) text = "";
        text += c;
    }
    public void Backspace() { KeepLastWord(); if (text.Length > 0) text = text.Substring(0, text.Length - 1); }
    // A converted line is kept whole only for undo; once typing goes on, only its last word matters.
    public void KeepLastWord()
    {
        if (original != null) text = text.Substring(text.TrimEnd().LastIndexOf(' ') + 1);
        original = null;
    }
    public void Clear() { text = ""; original = null; }
    public void Replaced(string before, string after) { text = after; original = before; }
}
