using System;

static class Tests
{
    static int failed, total;
    static void Eq(string name, object got, object want)
    {
        total++;
        if (!Equals(got, want)) { failed++; Console.WriteLine("FAIL " + name + ": got [" + got + "] want [" + want + "]"); }
    }
    static int Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Converter c = Native.BuildConverter(); // the real layouts installed on this computer
        if (c == null) { Console.WriteLine("Hebrew/English layout missing"); return 1; }

        string en = "ertyuiopasdfghjkl;zxcvbnm,.", he = "קראטוןםפשדגכעיחלךףזסבהנמצתץ";
        for (int i = 0; i < en.Length; i++)
        {
            Eq("en " + en[i], c.Convert(en[i].ToString(), true), he[i].ToString());
            Eq("he " + he[i], c.Convert(he[i].ToString(), false), en[i].ToString());
        }
        foreach (var p in new[] { "q|/", "w|'", "/|.", "'|,", "yuc|טוב", "t,|את", "akuo guko|שלום עולם", "tr.|ארץ", "ft;|כאף", "1234|1234" })
        {
            string[] s = p.Split('|');
            Eq("en>he " + s[0], c.Convert(s[0], true), s[1]);
            Eq("he>en " + s[1], c.Convert(s[1], false), s[0]);
        }
        Eq("capitals", c.Convert("Yuc AKUO", true), "טוב שלום");
        Eq("hello", c.Convert("יקךךם", false), "hello");
        Eq("what", c.Convert("'ישא", false), "what");
        Eq("latin kept", c.Convert("יקךךם USB", false), "hello USB");
        Eq("newline", c.Convert("yuc\r\nyuc", true), "טוב\r\nטוב");
        for (char x = ' '; x < 127; x++)
            if (!char.IsUpper(x)) Eq("round trip " + x, c.Convert(c.Convert(x.ToString(), true), false), x.ToString());

        Eq("line keeps good words", c.ConvertWords("שלום, akuo t, guko", true), "שלום, שלום את עולם");
        Eq("line to english", c.ConvertWords("good, יקךךם 12 - 'ישא", false), "good, hello 12 - what");
        Eq("only punctuation", c.ConvertWords(",", true), "ת");
        Eq("last word", Converter.LastWord("שלום akuo  "), "akuo");

        Eq("dir en", Converter.GoesToHebrew("yuc", true), true);
        Eq("dir he", Converter.GoesToHebrew("טוב", false), false);
        Eq("dir none en", Converter.GoesToHebrew(",", false), true);
        Eq("dir none he", Converter.GoesToHebrew("/", true), false);

        var b = new WordBuffer();
        foreach (char x in "abc yuc") b.Type(x);
        Eq("only last word", b.Text, "yuc");
        b.Type(' '); Eq("space kept", b.Text, "yuc ");
        b.Backspace(); b.Backspace(); Eq("backspace", b.Text, "yu");
        b.Replaced("Yuc", "טוב"); Eq("undo text", b.Original, "Yuc");
        b.Type('x'); Eq("undo gone", b.Original, null);
        b.Replaced("akuo guko ", "שלום עולם "); b.Backspace(); Eq("after a line, last word only", b.Text, "עולם");
        b.Replaced("akuo guko", "שלום עולם"); b.KeepLastWord();
        Eq("word key after a line", b.Text, "עולם"); Eq("and it is not an undo", b.Original, null);
        b.Clear(); b.Backspace(); b.Type(' '); Eq("empty", b.Text, "");

        Console.WriteLine((total - failed) + "/" + total + " passed");
        return failed == 0 ? 0 : 1;
    }
}
